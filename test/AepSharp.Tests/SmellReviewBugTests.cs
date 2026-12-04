using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// The bugs the code-smells review of the editing stack noted in passing (0.14.2): each test failed, or would fail,
/// before its fix, and none needs the corpus.
/// </summary>
public class SmellReviewBugTests
{
    private static RifxBlock Block(string type, byte[] data) => new() { Type = type, Size = (uint)data.Length, Data = data };

    private static RifxBlock List(string identifier, params RifxBlock[] blocks)
    {
        var list = new RifxList { Identifier = identifier };
        list.Blocks.AddRange(blocks);
        return new RifxBlock { Type = "LIST", Data = list };
    }

    private static AepItem Item(ushort type, params RifxBlock[] blocks)
    {
        var idta = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(idta, type);
        BinaryPrimitives.WriteUInt32BigEndian(idta.AsSpan(16), 42);
        var item = new RifxList { Identifier = "Item" };
        item.Blocks.Add(Block("Utf8", Encoding.UTF8.GetBytes("item")));
        item.Blocks.Add(Block("idta", idta));
        item.Blocks.AddRange(blocks);
        return AepItem.Parse(item, new AepProject());
    }

    // ---- A synthetic key past 2,147 s overflowed its microsecond units ----

    [Theory]
    [InlineData(1.5)]
    [InlineData(2147)]
    [InlineData(3600)]
    [InlineData(-3600)]
    [InlineData(86_400)]
    [InlineData(1e9)]
    public void ASyntheticKeyKeepsItsTimeAtAnyLength(double time)
    {
        var key = AepKeyframe.Create(time, [1]);

        Assert.InRange(Math.Abs(key.Time - time), 0, 0.5 / key.TimeBase);
        Assert.True(key.TimeBase >= 1 && key.TimeBase <= 1_000_000);
    }

    [Fact]
    public void ASyntheticKeyIsTimedToTheMicrosecondWhereItFits() =>
        Assert.Equal(1_000_000u, AepKeyframe.Create(2147, [1]).TimeBase);

    [Fact]
    public void KeysAnHourInEvaluateBetweenThem()
    {
        IReadOnlyList<AepKeyframe> keys =
        [
            AepKeyframe.Create(3000, [0], KeyframeInterpolation.Linear),
            AepKeyframe.Create(4000, [100], KeyframeInterpolation.Linear),
        ];

        Assert.Equal(50, Keyframes.Evaluate(3500, keys)![0], 6);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(3e9)]
    [InlineData(-3e9)]
    public void ASyntheticKeyOutsideTheStoredRangeIsRefused(double time) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AepKeyframe.Create(time, [1]));

    // ---- A zero divisor read NaN or Infinity ----

    [Fact]
    public void FootageWithAZeroDurationDivisorHasNoDuration()
    {
        var sspc = new byte[64];
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(38), 10);
        var opti = new byte[8];
        Encoding.ASCII.GetBytes("Soli").CopyTo(opti, 0);

        var footage = Item(0x07, List("Pin ", Block("sspc", sspc), Block("opti", opti)));

        Assert.Equal(0, footage.DurationSeconds);
    }

    [Theory]
    [InlineData(0u, 2400u, 0, 10)]   // no frame-rate divisor
    [InlineData(100u, 0u, 24, 0)]    // no duration divisor
    public void ACompositionWithAZeroDivisorReadsZero(uint fpsDivisor, uint secDivisor, double framerate, double duration)
    {
        var cdta = new byte[144];
        BinaryPrimitives.WriteUInt32BigEndian(cdta.AsSpan(4), fpsDivisor);
        BinaryPrimitives.WriteUInt32BigEndian(cdta.AsSpan(8), 2400);
        BinaryPrimitives.WriteUInt32BigEndian(cdta.AsSpan(44), 24_000);
        BinaryPrimitives.WriteUInt32BigEndian(cdta.AsSpan(48), secDivisor);

        var composition = Item(0x04, Block("cdta", cdta));

        Assert.Equal(framerate, composition.Framerate);
        Assert.Equal(duration, composition.DurationSeconds);
    }

    // ---- A pard shorter than its 48-byte header failed the whole project ----

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(30)]
    [InlineData(47)]
    public void AShortPardIsReadAsFarAsItGoes(int length)
    {
        var pard = new byte[length];
        if (length >= 16)
            pard[15] = (byte)PropertyType.Color;
        if (length >= 20)
            Encoding.ASCII.GetBytes("Tint").CopyTo(pard, 16);

        var property = AepProperty.ParseFromBlocks([Block("pard", pard)], "ADBE Tint-0001");

        Assert.Same(pard, property.Definition!.GetBytes());
        Assert.Equal(length >= 16 ? PropertyType.Color : PropertyType.Custom, property.PropertyType);
        Assert.Equal(length >= 20 ? "Tint" : "ADBE Tint-0001", property.Name);
        Assert.Null(property.Value);
    }

    // ---- AddKeyframe creates an effect's value record before its last refusals ----

    // AddKeyframe adds the record of a parameter at its default, then refuses a record it cannot key, which would
    // leave the record behind. Every kind of record it adds can be keyed, so that refusal is never reached; a kind
    // added later must keep it so.
    [Theory]
    [InlineData(1)]   // integer slider
    [InlineData(2)]   // fixed slider
    [InlineData(3)]   // angle
    [InlineData(4)]   // checkbox
    [InlineData(5)]   // colour
    [InlineData(6)]   // 2D point
    [InlineData(7)]   // popup
    [InlineData(10)]  // float slider
    public void EveryEffectRecordAddedAtItsDefaultCanBeKeyed(byte controlType)
    {
        var pard = new byte[148];
        pard[15] = controlType;
        var (_, record) = EffectValueRecord.Create("ADBE Param-0001", "Param", pard, 2400, 16.0 / 9);
        var tdbs = (RifxList)record.Data;

        var property = AepProperty.ParseFromList(tdbs, "ADBE Param-0001");
        var tdb4 = tdbs.FindByType("tdb4")!.GetBytes();

        Assert.Equal(0, property.KeyframeCount);
        Assert.Null(tdbs.SublistFind("list"));
        Assert.True(tdb4.Length >= KeyframeList.Tdb4MinLength);
        Assert.NotNull(KeyframeList.LayoutOfStatic(tdbs.FindByType("cdat")!.GetBytes().Length, property.Dimensions,
            property.IsSpatial, KeyframeDecoder.UsesSpatialRecord(tdb4, property.Dimensions)));
    }
}
