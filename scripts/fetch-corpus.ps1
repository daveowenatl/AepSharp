<#
.SYNOPSIS
    Fetches the EffectCraft After Effects test corpus at a pinned commit and verifies every file.

.DESCRIPTION
    The corpus (github.com/storytold/effectcraft-corpus, MIT OR Apache-2.0) holds projects saved by
    After Effects 2026 with one change per composition; test/AepSharp.Tests/CorpusTests.cs reads it
    through the AEPSHARP_CORPUS environment variable and skips without it. The files stay out of this
    repository. The hashes below are kept here, not read from the fetched repository, so a changed
    corpus cannot vouch for itself. To move the pin, change $Commit and replace the hashes with the
    new commit's SHA256SUMS lines (EffectCraft's crates/aep/tests/fixtures/corpus.lock tracks them).

.PARAMETER Destination
    Where to clone the corpus. Defaults to ../effectcraft-corpus beside this repository.

.EXAMPLE
    ./scripts/fetch-corpus.ps1
    $env:AEPSHARP_CORPUS = (Resolve-Path ../effectcraft-corpus/aep)
    dotnet test
#>
param([string]$Destination = (Join-Path $PSScriptRoot '../../effectcraft-corpus'))

$ErrorActionPreference = 'Stop'
$Repo = 'https://github.com/storytold/effectcraft-corpus.git'
$Commit = '97262276f625afdeeb61787e4cbb74b3f17af510'
$Hashes = @{
    'aep/3d.aep'              = '4a51318c4b37fa95e2c02682183d3982fdfbe1870dc50ba729b776d1826f982e'
    'aep/aepx-pair.aep'       = 'da8ba17d095ddb1576db658ad28a3966d7231244cf0391f77d71d7aa68c6e085'
    'aep/aepx-pair.aepx'      = '59e79c1621de108a4960d2bb6b14bc54e39df658f459af777b50fa95f2b7b32b'
    'aep/effects.aep'         = '2e1a59562b52eb97ce32ccc7810a54f0671eae567d1d9869041b391d3cc4a20c'
    'aep/empty.aep'           = '1e10b8ee47f43c5cd6e19710fbab28f498f8b73dbfa1a8f830ae41ad3b1c19ef'
    'aep/footage-precomp.aep' = 'b4ee29ebd0d46b6013efc05c0f8cce4be61ce2d5b8bc38c5a814b86bceeee286'
    'aep/fx-switch.aep'       = '7e162f536d422daffbe909b50fdd83d7160c6b150ce6c34216c65dba46ab87cb'
    'aep/keyframes.aep'       = 'baad5a326f255797c03b3cc0a776524b7eabfb217fbc301b0596ac3e4e97d71b'
    'aep/layers-comps.aep'    = '57184fec75ec8892ac6c8ac360274fdaa4fc4ed39093f969f30a45fbf2afaf9e'
    'aep/markers.aep'         = 'fca73b3e4f5398a0ab686b74d8eb3e1c2dd37c7db0e8a31b2e0f45ba0bb3c8ff'
    'aep/masks.aep'           = '93d6a9f2a2980d999bcb628a4e7220d1922b1c535d535663f69043778322d72f'
    'aep/settings-a.aep'      = 'c3255249dd29279cc6a14c156a0acb82b0bc255a0be77c0178a9c4bc891206a5'
    'aep/settings-b.aep'      = 'b4a61e988743b0f6b5a7ad6875f958ccf173fcf0d7d6097c441a0aa71c5e1fd7'
    'aep/settings-c.aep'      = '71ba74dade2ef411026a55a945d573cf059ff03aeb2d527fe2c6833e13174df3'
    'aep/shapes.aep'          = '9035039df7c34f04c33337719a2fef5ba93db5d2317434eb3476906571654d3b'
    'aep/styles.aep'          = '5fe35e08d05e72583fdd19e02878cc974136736e39090fab9d84d132fb2b4d35'
    'aep/text.aep'            = 'fded434b54532f9001c53a3482deed0c157f76ee067b354a801ec9c2747002db'
}

if (-not (Test-Path (Join-Path $Destination '.git'))) {
    git clone --quiet --no-checkout $Repo $Destination
    if ($LASTEXITCODE -ne 0) { throw "git clone failed" }
}
git -C $Destination fetch --quiet origin $Commit
if ($LASTEXITCODE -ne 0) { throw "git fetch of $Commit failed" }
git -C $Destination -c advice.detachedHead=false checkout --quiet $Commit
if ($LASTEXITCODE -ne 0) { throw "git checkout of $Commit failed" }

$bad = foreach ($entry in $Hashes.GetEnumerator()) {
    $file = Join-Path $Destination $entry.Key
    if (-not (Test-Path $file)) { "missing: $($entry.Key)"; continue }
    $actual = (Get-FileHash -Algorithm SHA256 $file).Hash.ToLowerInvariant()
    if ($actual -ne $entry.Value) { "hash mismatch: $($entry.Key)" }
}
if ($bad) { throw "Corpus verification failed:`n$($bad -join "`n")" }

$aep = (Resolve-Path (Join-Path $Destination 'aep')).Path
Write-Host "Corpus verified at $Commit ($($Hashes.Count) files)."
Write-Host "Set: `$env:AEPSHARP_CORPUS = '$aep'"
