param(
    [Parameter(Mandatory=$true)][string]$ReaderPath,
    [switch]$CompileOnly
)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetDirectoryName($PSScriptRoot)
$testDirectory = Join-Path ([IO.Path]::GetTempPath()) ('TaskbarSelect-reader-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $testDirectory
$testExecutable = Join-Path $testDirectory 'PreviewReaderContractTests.exe'
$nativeTests = Join-Path $testDirectory 'PopupCardTests.exe'
$testReader = Join-Path $testDirectory 'MultiAppPopupCache.dll'
try {
    Copy-Item -LiteralPath $ReaderPath -Destination $testReader
    & (Join-Path $repoRoot 'Build.ps1') -ReaderContractOnly -OutputDirectory $testDirectory
    & (Join-Path $PSScriptRoot 'Build-PopupReader.ps1') -TestExecutable -OutputPath $nativeTests `
        -SourcePath (Join-Path $repoRoot 'tests\NativeThumbnailTrial\PopupCardTests.c')
    if (-not $CompileOnly) {
        & $nativeTests
        if ($LASTEXITCODE -ne 0) { throw "Native popup card checks failed: $LASTEXITCODE" }
        & $testExecutable
        if ($LASTEXITCODE -ne 0) { throw "Native thumbnail reader contract checks failed: $LASTEXITCODE" }
    }
} finally {
    foreach ($file in @($testExecutable, $nativeTests, $testReader)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    Remove-Item -LiteralPath $testDirectory
}
