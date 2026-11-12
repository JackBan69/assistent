$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $MyInvocation.MyCommand.Path))
$distDirectory = Join-Path $repoRoot 'dist'
$publishDirectory = Join-Path $distDirectory 'Assistent-portable-win-x64'
$archivePath = Join-Path $distDirectory 'Assistent-portable-win-x64.zip'
$projectPath = Join-Path $repoRoot 'src\Assistent.csproj'
$markerPath = Join-Path $repoRoot 'src\portable.mode'
$readmePath = Join-Path $repoRoot 'PORTABLE_README.txt'

foreach ($requiredPath in @($projectPath, $markerPath, $readmePath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Не найден обязательный файл: $requiredPath"
    }
}

[System.IO.Directory]::CreateDirectory($distDirectory) | Out-Null

$resolvedDistDirectory = [System.IO.Path]::GetFullPath($distDirectory).TrimEnd('\') + '\'
$resolvedPublishDirectory = [System.IO.Path]::GetFullPath($publishDirectory)
if (-not $resolvedPublishDirectory.StartsWith($resolvedDistDirectory, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Папка публикации находится за пределами dist: $resolvedPublishDirectory"
}

if (Test-Path -LiteralPath $publishDirectory) {
    Remove-Item -LiteralPath $publishDirectory -Recurse -Force
}
if (Test-Path -LiteralPath $archivePath) {
    Remove-Item -LiteralPath $archivePath -Force
}

dotnet publish $projectPath `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $publishDirectory `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true

if ($LASTEXITCODE -ne 0) {
    throw "Сборка переносимой версии завершилась с кодом $LASTEXITCODE"
}

$symbolsPath = Join-Path $publishDirectory 'Assistent.pdb'
if (Test-Path -LiteralPath $symbolsPath) {
    Remove-Item -LiteralPath $symbolsPath -Force
}

Copy-Item -LiteralPath $markerPath -Destination (Join-Path $publishDirectory 'portable.mode')
Copy-Item -LiteralPath $readmePath -Destination (Join-Path $publishDirectory 'README.txt')
Compress-Archive -Path (Join-Path $publishDirectory '*') -DestinationPath $archivePath -CompressionLevel Optimal

Write-Host "Готово: $archivePath"
