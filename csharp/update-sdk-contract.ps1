[CmdletBinding(DefaultParameterSetName = "Directory")]
param(
    [Parameter(Mandatory = $true, ParameterSetName = "Directory")]
    [string] $BundleDirectory,

    [Parameter(Mandatory = $true, ParameterSetName = "Uri")]
    [uri] $BundleUri,

    [string] $NodeToolRelease,

    [Parameter(Mandatory = $true)]
    [string] $MinimumServerVersion,

    [switch] $SkipTests
)

$ErrorActionPreference = "Stop"
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$contractRoot = [IO.Path]::GetFullPath(
    (Join-Path $repoRoot "contracts\sdk-v1"))
$bundleTarget = [IO.Path]::GetFullPath((Join-Path $contractRoot "bundle"))
$temporaryRoot = Join-Path $contractRoot (".update-" + [guid]::NewGuid().ToString("N"))

function Get-LowerSha256([byte[]] $Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        return -join ($sha.ComputeHash($Bytes) | ForEach-Object {
            $_.ToString("x2", [Globalization.CultureInfo]::InvariantCulture)
        })
    }
    finally {
        $sha.Dispose()
    }
}

function Test-Bundle([string] $Root) {
    $indexPath = Join-Path $Root "sdk-v1.bundle.json"
    if (-not (Test-Path -LiteralPath $indexPath -PathType Leaf)) {
        throw "Bundle is missing sdk-v1.bundle.json: $Root"
    }

    $index = Get-Content -LiteralPath $indexPath -Raw | ConvertFrom-Json
    if ($index.bundle_format -ne 1 -or $index.protocol_version -ne "1") {
        throw "Unsupported SDK contract bundle format or protocol version."
    }

    $digestLines = [Collections.Generic.List[string]]::new()
    foreach ($entry in $index.files) {
        $relative = [string]$entry.path
        $path = [IO.Path]::GetFullPath(
            (Join-Path $Root ($relative.Replace("/", [IO.Path]::DirectorySeparatorChar))))
        $rootPrefix = [IO.Path]::GetFullPath($Root).TrimEnd(
            [IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
        if (-not $path.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Bundle entry escapes its root: $relative"
        }
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Bundle entry is missing: $relative"
        }

        $bytes = [IO.File]::ReadAllBytes($path)
        $hash = Get-LowerSha256 $bytes
        if ($bytes.LongLength -ne [long]$entry.size -or $hash -ne [string]$entry.sha256) {
            throw "Bundle entry digest or size mismatch: $relative"
        }
        $digestLines.Add("$hash  $relative`n")
    }

    $sortedDigestLines = $digestLines.ToArray()
    [Array]::Sort($sortedDigestLines, [StringComparer]::Ordinal)
    $digestText = [string]::Concat($sortedDigestLines)
    $digest = Get-LowerSha256 ([Text.Encoding]::UTF8.GetBytes($digestText))
    if ($digest -ne [string]$index.bundle_digest) {
        throw "Bundle digest mismatch: expected $($index.bundle_digest), calculated $digest"
    }
    return $index
}

function Get-OperationMap([string] $Root) {
    $manifestPath = Join-Path $Root "schema\sdk-v1.operations.json"
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $result = @{}
    foreach ($operation in $manifest.operations) {
        $result[[string]$operation.id] =
            $operation | ConvertTo-Json -Compress -Depth 100
    }
    return $result
}

function Write-SemanticDiff([string] $OldRoot, [string] $NewRoot) {
    if (-not (Test-Path -LiteralPath $OldRoot -PathType Container)) {
        Write-Host "Contract semantic diff: initial pin"
        return
    }
    $old = Get-OperationMap $OldRoot
    $new = Get-OperationMap $NewRoot
    $added = @($new.Keys | Where-Object { -not $old.ContainsKey($_) } | Sort-Object)
    $removed = @($old.Keys | Where-Object { -not $new.ContainsKey($_) } | Sort-Object)
    $changed = @($new.Keys | Where-Object {
        $old.ContainsKey($_) -and $old[$_] -ne $new[$_]
    } | Sort-Object)
    Write-Host "Contract semantic diff: +$($added.Count) -$($removed.Count) ~$($changed.Count)"
    if ($added.Count) { Write-Host "  Added: $($added -join ', ')" }
    if ($removed.Count) { Write-Host "  Removed: $($removed -join ', ')" }
    if ($changed.Count) { Write-Host "  Changed: $($changed -join ', ')" }
}

function Invoke-WireGenerator {
    $generator = Join-Path $PSScriptRoot "generate-sdk-wire.py"
    if (Get-Command py -ErrorAction SilentlyContinue) {
        & py -3 $generator
    }
    elseif (Get-Command python3 -ErrorAction SilentlyContinue) {
        & python3 $generator
    }
    elseif (Get-Command python -ErrorAction SilentlyContinue) {
        & python $generator
    }
    else {
        throw "Python 3 is required to regenerate the SDK wire inventory."
    }
    if ($LASTEXITCODE -ne 0) {
        throw "SDK wire generation failed with exit code $LASTEXITCODE."
    }
}

New-Item -ItemType Directory -Path $temporaryRoot | Out-Null
try {
    if ($PSCmdlet.ParameterSetName -eq "Uri") {
        $archive = Join-Path $temporaryRoot "contract.tar"
        Invoke-WebRequest -Uri $BundleUri -OutFile $archive
        $extracted = Join-Path $temporaryRoot "extracted"
        New-Item -ItemType Directory -Path $extracted | Out-Null
        & tar -xf $archive -C $extracted
        if ($LASTEXITCODE -ne 0) {
            throw "Could not extract contract bundle archive."
        }
        $indexFile = Get-ChildItem -LiteralPath $extracted -Filter "sdk-v1.bundle.json" -Recurse |
            Select-Object -First 1
        if ($null -eq $indexFile) {
            throw "Downloaded archive does not contain sdk-v1.bundle.json."
        }
        $incomingRoot = $indexFile.Directory.FullName
    }
    else {
        $incomingRoot = (Resolve-Path -LiteralPath $BundleDirectory).Path
    }

    $index = Test-Bundle $incomingRoot
    if ($NodeToolRelease) {
        if ($index.release -and $index.release -ne $NodeToolRelease) {
            throw "Bundle release '$($index.release)' does not match requested '$NodeToolRelease'."
        }
    }
    elseif ($index.release) {
        $NodeToolRelease = [string]$index.release
    }

    Write-SemanticDiff $bundleTarget $incomingRoot
    $stagedBundle = Join-Path $temporaryRoot "bundle"
    Copy-Item -LiteralPath $incomingRoot -Destination $stagedBundle -Recurse
    Test-Bundle $stagedBundle | Out-Null

    $expectedTarget = Join-Path $contractRoot "bundle"
    if ($bundleTarget -ne [IO.Path]::GetFullPath($expectedTarget)) {
        throw "Refusing to replace unexpected contract target: $bundleTarget"
    }
    if (Test-Path -LiteralPath $bundleTarget) {
        Remove-Item -LiteralPath $bundleTarget -Recurse -Force
    }
    Move-Item -LiteralPath $stagedBundle -Destination $bundleTarget

    $lock = [ordered]@{
        bundle_digest = [string]$index.bundle_digest
        bundle_format = [int]$index.bundle_format
        bundle_path = "bundle"
        minimum_server_version = $MinimumServerVersion
        nodetool_commit = [string]$index.commit
        nodetool_release = if ($NodeToolRelease) { $NodeToolRelease } else { $null }
        protocol_version = [string]$index.protocol_version
        source_kind = if ($NodeToolRelease) { "release" } else { "candidate_commit" }
    }
    $lockJson = ($lock | ConvertTo-Json -Depth 5) + "`n"
    [IO.File]::WriteAllText(
        (Join-Path $contractRoot "contract.lock.json"),
        $lockJson,
        [Text.UTF8Encoding]::new($false))

    Invoke-WireGenerator
    if (-not $SkipTests) {
        & dotnet test (Join-Path $PSScriptRoot "Nodetool.SDK.Tests\Nodetool.SDK.Tests.csproj") `
            -c Release --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "SDK conformance tests failed with exit code $LASTEXITCODE."
        }
    }

    Write-Host "Pinned SDK v1 bundle $($index.bundle_digest) from commit $($index.commit)."
}
finally {
    if (Test-Path -LiteralPath $temporaryRoot) {
        Remove-Item -LiteralPath $temporaryRoot -Recurse -Force
    }
}
