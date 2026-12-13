param(
    [string]$ServerDir = 'D:\HomeMusic',
    [string]$OutputDir = '',
    [string]$DiscordClientId = '',
    [string]$WebView2Version = '1.0.4370.26',
    [switch]$CreateDesktopShortcut,
    [switch]$SkipIcon
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'dist'
}

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    throw 'Не найден компилятор .NET Framework 4.x (C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe).'
}

$srcFile = Join-Path $repoRoot 'src\HomeMusicApp.cs'
if (-not (Test-Path $srcFile)) {
    throw "Не найден исходник: $srcFile"
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

$coreDll = Join-Path $OutputDir 'Microsoft.Web.WebView2.Core.dll'
$wfDll = Join-Path $OutputDir 'Microsoft.Web.WebView2.WinForms.dll'
$loaderDll = Join-Path $OutputDir 'WebView2Loader.dll'

if (-not (Test-Path $coreDll) -or -not (Test-Path $wfDll) -or -not (Test-Path $loaderDll)) {
    $pkgDir = Join-Path $OutputDir '_pkg'
    New-Item -ItemType Directory -Path $pkgDir -Force | Out-Null
    $zipPath = Join-Path $pkgDir 'wv2.zip'
    $nupkgUrl = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$WebView2Version/microsoft.web.webview2.$WebView2Version.nupkg"
    Write-Host "Скачиваю Microsoft.Web.WebView2 $WebView2Version..."
    curl.exe -fL -sS -o $zipPath $nupkgUrl
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось скачать пакет Microsoft.Web.WebView2.' }

    Expand-Archive -Path $zipPath -DestinationPath $pkgDir -Force
    Copy-Item (Join-Path $pkgDir 'lib\net462\Microsoft.Web.WebView2.Core.dll') $coreDll -Force
    Copy-Item (Join-Path $pkgDir 'lib\net462\Microsoft.Web.WebView2.WinForms.dll') $wfDll -Force
    Copy-Item (Join-Path $pkgDir 'runtimes\win-x64\native\WebView2Loader.dll') $loaderDll -Force
    Remove-Item -Recurse -Force $pkgDir
}

$icoPath = Join-Path $OutputDir 'homemusic.ico'
$repoIco = Join-Path $repoRoot 'assets\homemusic.ico'
$repoPng = Join-Path $repoRoot 'assets\homemusic.png'
$pngPath = if (Test-Path $repoPng) { $repoPng } else { Join-Path $ServerDir 'web\public\icons\icon-512.png' }
$dockerCmd = Get-Command docker -ErrorAction SilentlyContinue
if (-not $dockerCmd -and (Test-Path 'D:\Docker\Docker\resources\bin\docker.exe')) {
    $dockerExe = 'D:\Docker\Docker\resources\bin\docker.exe'
} elseif ($dockerCmd) {
    $dockerExe = $dockerCmd.Source
} else {
    $dockerExe = $null
}

if (-not $SkipIcon -and -not (Test-Path $icoPath)) {
    if (Test-Path $repoIco) {
        Copy-Item $repoIco $icoPath -Force
    } elseif ((Test-Path $pngPath) -and $dockerExe) {
        try {
            & $dockerExe info *> $null
            if ($LASTEXITCODE -eq 0) {
                $iconSrcDir = Split-Path $pngPath -Parent
                $iconSrcName = Split-Path $pngPath -Leaf
                & $dockerExe run --rm -v "${iconSrcDir}:/src:ro" -v "${OutputDir}:/out" homemusic-hub:local `
                    python -c "from PIL import Image; Image.open('/src/$iconSrcName').save('/out/homemusic.ico', format='ICO', sizes=[(256,256),(128,128),(64,64),(48,48),(32,32),(16,16)])" *> $null
            }
        } catch {
        }
    }
}

$outExe = Join-Path $OutputDir 'HomeMusic.exe'
$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/utf8output',
    "/out:$outExe",
    '/r:System.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Web.Extensions.dll',
    "/r:$coreDll",
    "/r:$wfDll"
)
if (Test-Path $icoPath) {
    $cscArgs += "/win32icon:$icoPath"
}
$cscArgs += $srcFile

Write-Host 'Собираю HomeMusic.exe...'
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw 'Ошибка компиляции HomeMusic.exe.' }

$srcSetup = Join-Path $repoRoot 'src\HomeMusicSetup.cs'
if (Test-Path $srcSetup) {
    $outSetup = Join-Path $OutputDir 'HomeMusicSetup.exe'
    $setupArgs = @(
        '/nologo',
        '/target:winexe',
        '/platform:x64',
        '/optimize+',
        '/utf8output',
        "/out:$outSetup",
        '/r:System.dll',
        '/r:System.Drawing.dll',
        '/r:System.Windows.Forms.dll',
        '/r:System.Web.Extensions.dll',
        '/r:System.IO.Compression.dll',
        '/r:System.IO.Compression.FileSystem.dll'
    )
    if (Test-Path $icoPath) {
        $setupArgs += "/win32icon:$icoPath"
    }
    $setupArgs += $srcSetup
    Write-Host 'Собираю HomeMusicSetup.exe...'
    & $csc @setupArgs
    if ($LASTEXITCODE -ne 0) { throw 'Ошибка компиляции HomeMusicSetup.exe.' }
}

$cfgPath = Join-Path $OutputDir 'homemusic.json'
if (-not (Test-Path $cfgPath)) {
    $dockerDesktop = if (Test-Path 'D:\Docker\Docker\Docker Desktop.exe') {
        'D:\Docker\Docker\Docker Desktop.exe'
    } elseif (Test-Path "$env:ProgramFiles\Docker\Docker\Docker Desktop.exe") {
        "$env:ProgramFiles\Docker\Docker\Docker Desktop.exe"
    } else {
        ''
    }

    $cfg = @{
        serverDir        = $ServerDir
        hubUrl           = 'http://localhost:8080/'
        dockerExe        = if ($dockerExe) { $dockerExe } else { 'docker' }
        dockerDesktopExe = $dockerDesktop
        discordClientId  = $DiscordClientId
        fallbackCoverUrl = 'https://raw.githubusercontent.com/justman-1/HomeMusic-public/master/web/public/icons/icon-512.png'
    }
    $json = $cfg | ConvertTo-Json -Depth 4
    [System.IO.File]::WriteAllText($cfgPath, $json + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
}

if ($CreateDesktopShortcut) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $lnkPath = Join-Path $desktop 'HomeMusic.lnk'
    $ws = New-Object -ComObject WScript.Shell
    $sc = $ws.CreateShortcut($lnkPath)
    $sc.TargetPath = $outExe
    $sc.WorkingDirectory = $OutputDir
    if (Test-Path $icoPath) { $sc.IconLocation = $icoPath }
    $sc.Description = 'HomeMusic — настольное приложение'
    $sc.Save()
    Write-Host "Ярлык создан: $lnkPath"
}

Write-Host "Сборка готова: $outExe"
