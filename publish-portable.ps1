$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $MyInvocation.MyCommand.Path))
$distDirectory = Join-Path $repoRoot 'dist'
$publishDirectory = Join-Path $distDirectory 'Assistent-portable-win-x64'
$archivePath = Join-Path $distDirectory 'Assistent-portable-win-x64.zip'
$stagingDirectory = Join-Path $distDirectory '.Assistent-portable-win-x64-staging'
$stagingArchivePath = Join-Path $distDirectory '.Assistent-portable-win-x64-staging.zip'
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
foreach ($outputPath in @($publishDirectory, $stagingDirectory, $stagingArchivePath, $archivePath)) {
    $resolvedOutputPath = [System.IO.Path]::GetFullPath($outputPath)
    if (-not $resolvedOutputPath.StartsWith($resolvedDistDirectory, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Путь результата находится за пределами dist: $resolvedOutputPath"
    }
}

if (Test-Path -LiteralPath $stagingDirectory) {
    Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
}
if (Test-Path -LiteralPath $stagingArchivePath) {
    Remove-Item -LiteralPath $stagingArchivePath -Force
}

dotnet publish $projectPath `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $stagingDirectory `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true

if ($LASTEXITCODE -ne 0) {
    throw "Сборка переносимой версии завершилась с кодом $LASTEXITCODE"
}

$symbolsPath = Join-Path $stagingDirectory 'Assistent.pdb'
if (Test-Path -LiteralPath $symbolsPath) {
    Remove-Item -LiteralPath $symbolsPath -Force
}

Copy-Item -LiteralPath $markerPath -Destination (Join-Path $stagingDirectory 'portable.mode')
Copy-Item -LiteralPath $readmePath -Destination (Join-Path $stagingDirectory 'README.txt')

# Обновляем файлы приложения, сохраняя существующую папку data и другие файлы пользователя.
if (-not (Test-Path -LiteralPath $publishDirectory -PathType Container)) {
    [System.IO.Directory]::CreateDirectory($publishDirectory) | Out-Null
}
Copy-Item -Path (Join-Path $stagingDirectory '*') -Destination $publishDirectory -Recurse -Force

# В архив попадают только файлы приложения и инструкция, без пользовательской папки data.
$archiveEntries = @(
    (Join-Path $publishDirectory 'Assistent.exe'),
    (Join-Path $publishDirectory 'portable.mode'),
    (Join-Path $publishDirectory 'README.txt')
)
foreach ($entry in $archiveEntries) {
    if (-not (Test-Path -LiteralPath $entry -PathType Leaf)) {
        throw "Не найден файл для архива: $entry"
    }
}
Compress-Archive -Path $archiveEntries -DestinationPath $stagingArchivePath -CompressionLevel Optimal
Move-Item -LiteralPath $stagingArchivePath -Destination $archivePath -Force

Remove-Item -LiteralPath $stagingDirectory -Recurse -Force

Write-Host "Готово: $archivePath"
