param(
    [string]$ServerDir = 'D:\HomeMusic',
    [string]$MusicDir = 'D:\Music',
    [string]$AdminUser = 'admin',
    [string]$AdminPassword = '',
    [string]$SmtpUser = '',
    [string]$SmtpPassword = '',
    [string]$SmtpHost = 'smtp.gmail.com',
    [int]$SmtpPort = 587,
    [switch]$OpenFirewall,
    [switch]$UseFastlyMirrorHost,
    [switch]$UpdateSmtp,
    [switch]$SkipDockerIfRunning
)

$ErrorActionPreference = 'Stop'

function Resolve-Tool([string]$name, [string[]]$candidates) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

$gitExe = Resolve-Tool 'git' @('D:\Git\cmd\git.exe', 'C:\Program Files\Git\cmd\git.exe')
if (-not $gitExe) {
    throw 'Git не найден. Установите Git: winget install --id Git.Git --exact'
}

$dockerExe = Resolve-Tool 'docker' @('D:\Docker\Docker\resources\bin\docker.exe', 'C:\Program Files\Docker\Docker\resources\bin\docker.exe')
if (-not $dockerExe) {
    throw 'Docker не найден. Установите Docker Desktop с WSL2.'
}

$dockerDir = Split-Path $dockerExe -Parent
if ($env:Path -notlike "*$dockerDir*") {
    $env:Path = "$dockerDir;$env:Path"
}

& $dockerExe info *> $null
if ($LASTEXITCODE -ne 0) {
    throw 'Docker Desktop не запущен. Запустите Docker Desktop и повторите скрипт.'
}

if (-not (Test-Path $ServerDir)) {
    Write-Host "Клонирую justman-1/HomeMusic-public в $ServerDir..."
    & $gitExe clone https://github.com/justman-1/HomeMusic-public.git $ServerDir
    if ($LASTEXITCODE -ne 0) { throw 'Ошибка git clone.' }
} else {
    Write-Host "Папка $ServerDir уже существует — клонирование пропущено."
}

foreach ($sub in @('library', 'staging', '.trash', '.backups')) {
    $p = Join-Path $MusicDir $sub
    if (-not (Test-Path $p)) {
        New-Item -ItemType Directory -Path $p -Force | Out-Null
    }
}

$configYaml = Join-Path $ServerDir 'config.yaml'
if (-not (Test-Path $configYaml)) {
    Copy-Item (Join-Path $ServerDir 'config.example.yaml') $configYaml
}

$smtpUpdated = $false
$envPath = Join-Path $ServerDir '.env'
if (-not (Test-Path $envPath)) {
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()

    $b1 = New-Object byte[] 32
    $rng.GetBytes($b1)
    $fernetKey = [Convert]::ToBase64String($b1).Replace('+', '-').Replace('/', '_')

    $b2 = New-Object byte[] 24
    $rng.GetBytes($b2)
    $ndKey = -join ($b2 | ForEach-Object { $_.ToString('x2') })

    if ([string]::IsNullOrWhiteSpace($AdminPassword)) {
        $chars = 'abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789'.ToCharArray()
        $b3 = New-Object byte[] 14
        $rng.GetBytes($b3)
        $AdminPassword = -join ($b3 | ForEach-Object { $chars[$_ % $chars.Length] })
    }

    $envText = [System.IO.File]::ReadAllText((Join-Path $ServerDir '.env.example'))
    $envText = $envText -replace '(?m)^MUSIC_ROOT=.*$', "MUSIC_ROOT=$MusicDir"
    $envText = $envText -replace '(?m)^ND_PASSWORDENCRYPTIONKEY=.*$', "ND_PASSWORDENCRYPTIONKEY=$ndKey"
    $envText = $envText -replace '(?m)^NAVIDROME_ADMIN_USER=.*$', "NAVIDROME_ADMIN_USER=$AdminUser"
    $envText = $envText -replace '(?m)^NAVIDROME_ADMIN_PASSWORD=.*$', "NAVIDROME_ADMIN_PASSWORD=$AdminPassword"
    $envText = $envText -replace '(?m)^HUB_SECRET_KEY=.*$', "HUB_SECRET_KEY=$fernetKey"

    if (-not [string]::IsNullOrWhiteSpace($SmtpUser) -and -not [string]::IsNullOrWhiteSpace($SmtpPassword)) {
        $cleanPass = ($SmtpPassword -replace '\s+', '') -replace '\$', '$$$$'
        $envText = $envText -replace '(?m)^SMTP_HOST=[^\r\n]*', "SMTP_HOST=$SmtpHost"
        $envText = $envText -replace '(?m)^SMTP_PORT=[^\r\n]*', "SMTP_PORT=$SmtpPort"
        $envText = $envText -replace '(?m)^SMTP_USER=[^\r\n]*', "SMTP_USER=$SmtpUser"
        $envText = $envText -replace '(?m)^SMTP_PASSWORD=[^\r\n]*', "SMTP_PASSWORD=$cleanPass"
        $envText = $envText -replace '(?m)^SMTP_FROM=[^\r\n]*', "SMTP_FROM=$SmtpUser"
    }

    [System.IO.File]::WriteAllText($envPath, $envText, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Создан .env (NAVIDROME_ADMIN_USER=$AdminUser, NAVIDROME_ADMIN_PASSWORD=$AdminPassword)"
} else {
    $envText = [System.IO.File]::ReadAllText($envPath)
    if ($UpdateSmtp -and -not [string]::IsNullOrWhiteSpace($SmtpUser) -and -not [string]::IsNullOrWhiteSpace($SmtpPassword)) {
        $cleanPass = ($SmtpPassword -replace '\s+', '') -replace '\$', '$$$$'
        $envText = $envText -replace '(?m)^SMTP_HOST=[^\r\n]*', "SMTP_HOST=$SmtpHost"
        $envText = $envText -replace '(?m)^SMTP_PORT=[^\r\n]*', "SMTP_PORT=$SmtpPort"
        $envText = $envText -replace '(?m)^SMTP_USER=[^\r\n]*', "SMTP_USER=$SmtpUser"
        $envText = $envText -replace '(?m)^SMTP_PASSWORD=[^\r\n]*', "SMTP_PASSWORD=$cleanPass"
        $envText = $envText -replace '(?m)^SMTP_FROM=[^\r\n]*', "SMTP_FROM=$SmtpUser"
        [System.IO.File]::WriteAllText($envPath, $envText, (New-Object System.Text.UTF8Encoding($false)))
        $smtpUpdated = $true
        Write-Host "Обновлены SMTP-настройки в .env для $SmtpUser."
    } else {
        Write-Host 'Файл .env уже существует — ключи оставлены без изменений.'
    }
}

$env:DOCKER_BUILDKIT = '1'
$env:COMPOSE_PARALLEL_LIMIT = '4'

function Test-PypiFast {
    try {
        $req = [System.Net.HttpWebRequest]::Create('https://pypi.org/simple/hatchling/')
        $req.Method = 'HEAD'
        $req.Timeout = 2500
        $resp = $req.GetResponse()
        $resp.Close()
        return $true
    } catch {
        return $false
    }
}

Push-Location $ServerDir
try {
    $runningIds = @(& $dockerExe compose ps --status running -q 2>$null)
    if ($SkipDockerIfRunning -and $runningIds.Count -ge 2) {
        Write-Host 'Контейнеры сервера уже работают — долгая пересборка Docker пропущена.'
        if ($smtpUpdated) {
            Write-Host 'Применяю новые настройки почты к контейнеру hub...'
            & $dockerExe compose up -d --force-recreate --no-deps hub
            if ($LASTEXITCODE -ne 0) { throw 'Ошибка перезапуска hub.' }
        }
    } else {
        $hasHubImage = -not [string]::IsNullOrWhiteSpace((& $dockerExe images -q homemusic-hub:local 2>$null | Out-String).Trim())
        & $dockerExe compose pull --ignore-buildable
        if ($LASTEXITCODE -ne 0) { throw 'Ошибка docker compose pull.' }

        $useFastly = $UseFastlyMirrorHost -or (-not $hasHubImage -and -not (Test-PypiFast))
        if ($useFastly) {
            Write-Host 'Собираю homemusic-hub через быстрое зеркало PyPI (Fastly)...'
            & $dockerExe build --add-host=pypi.org:151.101.128.223 --add-host=files.pythonhosted.org:151.101.128.223 -t homemusic-hub:local -f hub/Dockerfile .
            if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки homemusic-hub:local.' }
            & $dockerExe compose up -d --no-build
        } else {
            & $dockerExe compose up -d --build
            if ($LASTEXITCODE -ne 0) {
                Write-Warning 'Обычная сборка не удалась, пробую резервный IP Fastly для PyPI (151.101.128.223)...'
                & $dockerExe build --add-host=pypi.org:151.101.128.223 --add-host=files.pythonhosted.org:151.101.128.223 -t homemusic-hub:local -f hub/Dockerfile .
                if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки homemusic-hub:local.' }
                & $dockerExe compose up -d --no-build
            }
        }
        if ($LASTEXITCODE -ne 0) { throw 'Ошибка docker compose up -d.' }
    }
} finally {
    Pop-Location
}

$launcherSrc = Join-Path $PSScriptRoot 'Start-HomeMusic.bat'
if (Test-Path $launcherSrc) {
    $launcherDst = Join-Path $ServerDir 'Start-HomeMusic.bat'
    $rawBat = [System.IO.File]::ReadAllText($launcherSrc)
    $crlfBat = $rawBat -replace "`r?`n", "`r`n"
    [System.IO.File]::WriteAllText($launcherDst, $crlfBat, (New-Object System.Text.UTF8Encoding($false)))
}

if ($OpenFirewall) {
    New-NetFirewallRule -DisplayName 'HomeMusic Navidrome (4533)' -Direction Inbound -Protocol TCP -LocalPort 4533 -Action Allow -Profile Private -ErrorAction SilentlyContinue | Out-Null
    New-NetFirewallRule -DisplayName 'HomeMusic Hub (8080)' -Direction Inbound -Protocol TCP -LocalPort 8080 -Action Allow -Profile Private -ErrorAction SilentlyContinue | Out-Null
    Write-Host 'Правила брандмауэра Windows для портов 4533 и 8080 (Private) добавлены.'
}

Write-Host ''
Write-Host 'Готово! Следующие шаги:'
Write-Host '1. Откройте http://localhost:4533 и создайте администратора Navidrome с логином/паролем из .env.'
Write-Host '2. Затем войдите в Хаб: http://localhost:8080'
