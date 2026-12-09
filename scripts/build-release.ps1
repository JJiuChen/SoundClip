param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDirectory = "dist\SoundClip-win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $project = Join-Path $root "src\SoundClip.App\SoundClip.App.csproj"
    $dist = Join-Path $root $OutputDirectory
    $singleExe = Join-Path $root "dist\SoundClip.exe"
    if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }

    dotnet publish $project `
        -c $Configuration `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $dist

    Copy-Item (Join-Path $root "README.md") $dist -Force
    Copy-Item (Join-Path $root "LICENSE") $dist -Force
    Copy-Item (Join-Path $root "RELEASE_NOTES.md") $dist -Force
    Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") $dist -Force
    $docs = Join-Path $dist "docs"
    New-Item -ItemType Directory -Force -Path $docs | Out-Null
    Copy-Item (Join-Path $root "docs\*") $docs -Recurse -Force

    $exe = Join-Path $dist "SoundClip.exe"
    if (-not (Test-Path $exe)) { throw "发布失败：没有找到 SoundClip.exe" }

    # GitHub Release 直接上传 dist/SoundClip.exe；文件夹版保留文档，便于本地分发。
    if (Test-Path $singleExe) { Remove-Item $singleExe -Force }
    Copy-Item -LiteralPath $exe -Destination $singleExe -Force
    if (-not (Test-Path $singleExe)) { throw "发布失败：没有生成 $singleExe" }

    $sizeMb = [math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 1)
    Write-Host "Publish complete: $exe ($sizeMb MB)"
    Write-Host "GitHub Release asset: $singleExe ($sizeMb MB)"
}
finally {
    Pop-Location
}
