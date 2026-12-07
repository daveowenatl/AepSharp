using System.Reflection;

namespace AepSharp.Tests;

public class PublicApiTests
{
    // The editing and saving API stays internal until it is complete; it will be made public in a preview release,
    // when this test is removed. The tests reach it through InternalsVisibleTo, so they pass either way: this one
    // fails if a method becomes public before then.
    [Theory]
    [InlineData(typeof(AepProject), nameof(AepProject.Save))]
    [InlineData(typeof(AepItem), nameof(AepItem.Rename))]
    [InlineData(typeof(AepItem), nameof(AepItem.SetSolidColor))]
    [InlineData(typeof(AepItem), nameof(AepItem.ReplaceSource))]
    [InlineData(typeof(AepLayer), nameof(AepLayer.Rename))]
    [InlineData(typeof(AepLayer), nameof(AepLayer.SetSourceText))]
    [InlineData(typeof(AepLayer), nameof(AepLayer.SetVideoEnabled))]
    [InlineData(typeof(AepLayer), nameof(AepLayer.SetSource))]
    [InlineData(typeof(AepProperty), nameof(AepProperty.SetValue))]
    [InlineData(typeof(AepProperty), nameof(AepProperty.SetLayerReference))]
    [InlineData(typeof(AepProperty), nameof(AepProperty.SetExpression))]
    [InlineData(typeof(AepProperty), nameof(AepProperty.SetExpressionEnabled))]
    [InlineData(typeof(AepProperty), nameof(AepProperty.AddKeyframe))]
    [InlineData(typeof(AepProperty), nameof(AepProperty.RemoveKeyframe))]
    [InlineData(typeof(AepKeyframe), nameof(AepKeyframe.SetValue))]
    [InlineData(typeof(AepKeyframe), nameof(AepKeyframe.SetTime))]
    [InlineData(typeof(AepMarker), nameof(AepMarker.SetComment))]
    public void TheEditingApiIsPublic(Type type, string method)
    {
        Assert.Contains(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static),
            m => m.Name == method);
    }
}
