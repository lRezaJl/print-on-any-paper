$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

try {
    Write-Host "==> Running Release tests..." -ForegroundColor Cyan
    dotnet test PrintOnAnyPaper.sln -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Tests failed with exit code $LASTEXITCODE" }

    $PortableDir = Join-Path $RepoRoot "dist\portable"
    if (Test-Path $PortableDir) { Remove-Item $PortableDir -Recurse -Force }
    New-Item -ItemType Directory -Path $PortableDir -Force | Out-Null

    Write-Host "==> Publishing portable single-file win-x64 executable..." -ForegroundColor Cyan
    dotnet publish "src\PrintOnAnyPaper.App\PrintOnAnyPaper.App.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -o $PortableDir

    if ($LASTEXITCODE -ne 0) { throw "Publish failed with exit code $LASTEXITCODE" }

    $ExePath = Join-Path $PortableDir "PrintOnAnyPaper.exe"
    if (Test-Path $ExePath) {
        $SizeMb = [Math]::Round((Get-Item $ExePath).Length / 1MB, 2)
        Write-Host "==> Portable build ready: $ExePath ($SizeMb MB)" -ForegroundColor Green
    } else {
        throw "Expected executable not found at $ExePath"
    }

    $Iscc = Get-Command iscc -ErrorAction SilentlyContinue
    if ($Iscc) {
        Write-Host "==> Inno Setup detected. Building installer..." -ForegroundColor Cyan
        & $Iscc.Source (Join-Path $RepoRoot "installer\PrintOnAnyPaper.iss")
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup build failed with exit code $LASTEXITCODE" }
        Write-Host "==> Installer build complete in dist\installer" -ForegroundColor Green
    } else {
        Write-Host "==> Note: Inno Setup (iscc) is not installed. installer\PrintOnAnyPaper.iss is ready for when you want to build the installer." -ForegroundColor Yellow
    }
}
finally {
    Pop-Location
}
