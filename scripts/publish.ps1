param(
    [string]$Version = "",
    [switch]$SkipRestore,
    [switch]$StopRunningApp
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

try {
    if (-not $SkipRestore) {
        Write-Host "==> Restoring NuGet packages..." -ForegroundColor Cyan
        dotnet restore PrintOnAnyPaper.sln
        if ($LASTEXITCODE -ne 0) { throw "Restore failed with exit code $LASTEXITCODE" }
    }

    Write-Host "==> Running Release tests..." -ForegroundColor Cyan
    dotnet test PrintOnAnyPaper.sln -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Tests failed with exit code $LASTEXITCODE" }

    $RunningApp = Get-Process -Name "PrintOnAnyPaper" -ErrorAction SilentlyContinue
    if ($RunningApp) {
        if ($StopRunningApp) {
            Write-Host "==> Stopping running PrintOnAnyPaper process..." -ForegroundColor Yellow
            $RunningApp | Stop-Process -Force
            Start-Sleep -Milliseconds 400
        } else {
            throw "PrintOnAnyPaper.exe is currently running (PID: $($RunningApp.Id -join ', ')). Close it or re-run with -StopRunningApp."
        }
    }

    $PortableDir = Join-Path $RepoRoot "dist\portable"
    if (Test-Path $PortableDir) { Remove-Item $PortableDir -Recurse -Force }
    New-Item -ItemType Directory -Path $PortableDir -Force | Out-Null

    Write-Host "==> Publishing portable single-file win-x64 executable..." -ForegroundColor Cyan
    $PublishArgs = @(
        "publish", "src\PrintOnAnyPaper.App\PrintOnAnyPaper.App.csproj",
        "-c", "Release",
        "-r", "win-x64",
        "--self-contained", "true",
        "-p:PublishSingleFile=true",
        "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:EnableCompressionInSingleFile=true",
        "-p:DebugType=none",
        "-p:DebugSymbols=false",
        "-o", $PortableDir
    )
    if ($Version) {
        $PublishArgs += "-p:Version=$Version"
    }

    & dotnet @PublishArgs
    if ($LASTEXITCODE -ne 0) { throw "Publish failed with exit code $LASTEXITCODE" }

    $ExePath = Join-Path $PortableDir "PrintOnAnyPaper.exe"
    if (Test-Path $ExePath) {
        $SizeMb = [Math]::Round((Get-Item $ExePath).Length / 1MB, 2)
        Write-Host "==> Portable build ready: $ExePath ($SizeMb MB)" -ForegroundColor Green
    } else {
        throw "Expected executable not found at $ExePath"
    }

    $IsccPath = $null
    $IsccCmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($IsccCmd) {
        $IsccPath = $IsccCmd.Source
    } else {
        $DefaultIscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        if (Test-Path $DefaultIscc) {
            $IsccPath = $DefaultIscc
        }
    }

    if ($IsccPath) {
        Write-Host "==> Inno Setup detected ($IsccPath). Building installer..." -ForegroundColor Cyan
        $IsccArgs = @()
        if ($Version) {
            $IsccArgs += "/DMyAppVersion=$Version"
        }
        $IsccArgs += (Join-Path $RepoRoot "installer\PrintOnAnyPaper.iss")
        & $IsccPath @IsccArgs
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup build failed with exit code $LASTEXITCODE" }
        Write-Host "==> Installer build complete in dist\installer" -ForegroundColor Green
    } else {
        Write-Host "==> Note: Inno Setup (iscc) is not installed. installer\PrintOnAnyPaper.iss is ready for when you want to build the installer." -ForegroundColor Yellow
    }
}
finally {
    Pop-Location
}
