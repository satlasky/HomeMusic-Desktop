# HomeMusic Desktop — сборка и установка на Windows

Набор скриптов, настольное Windows-приложение на базе `WebView2` и пошаговая инструкция по разворачиванию музыкального сервера [**HomeMusic**](https://github.com/justman-1/HomeMusic-public) (Navidrome + Хаб) на Windows 10/11 с входом по почте и интеграцией **Discord Rich Presence** (как у Spotify).

> **Важно про авторские права:** этот репозиторий содержит только оригинальную Windows-обёртку (`src/`), установочные скрипты (`scripts/`) и документацию (`README.md`). Исходный код сервера, веб-интерфейса и Android-клиента находится в официальном репозитории [justman-1/HomeMusic-public](https://github.com/justman-1/HomeMusic-public), скачивается оттуда напрямую при установке и подчиняется условиям его автора.

---

## Что добавлено в этой сборке

1. **Отдельное приложение для ПК (`HomeMusic.exe`) на встроенном Edge WebView2:**
   - Запускается в отдельном тёмном окне без вкладок и адресной строки, со своей иконкой и изолированной сессией (не зависит от вашего браузера).
   - Сворачивается в **системный трей** (область уведомлений Windows) как при минимизации (`—`), так и при закрытии окна (`×`), продолжая проигрывать музыку; левый клик по значку в трее открывает окно обратно, а полный выход выполняется через контекстное меню значка в трее (**Закрыть**).
   - Запоминает размер и положение окна (`userdata/window.txt`), открывает внешние ссылки в браузере по умолчанию.
   - При запуске после перезагрузки ПК **само проверяет сервер** (`http://localhost:8080/healthz`): если Docker или контейнеры выключены, тихо запускает Docker Desktop и `docker compose up -d`.
2. **Discord Rich Presence (`type: 2`, как у Spotify):**
   - При воспроизведении: в списке участников отображается `Слушает <Исполнитель>`, в профиле — заголовок `Слушает HomeMusic`, название трека, исполнителя, альбом, обложка (из каталога напрямую или через поиск iTunes для локальных файлов) и родная полоса прогресса Discord (`timestamps`). Переключения треков и пауза/возобновление отправляются в один пакет без промежуточных сбросов и ложных пауз.
   - На паузе: активность **не исчезает** — в списке участников отображается `Слушает HomeMusic`, а карточка в профиле остаётся со значком паузы (`⏸`), иконкой паузы на обложке и замороженной полосой прогресса (`00:37 ━━●────────── 05:57`) без убегающей линии прогресса. *(Поскольку в Discord RPC при отключении `timestamps` клиент Discord сам рисует счётчик времени на паузе `🎵 0:00`, полностью убрать эту строку без скрытия активности протокол Discord не позволяет.)*
   - При нажатии `×` в плеере или при полном выходе через трей (**Закрыть**) статус сразу очищается из Discord.
3. **Автоматический установщик для Windows (`scripts/install-server.ps1`):**
   - Поддерживает установку на отдельный диск (например, `D:\`), если на `C:\` мало места.
   - Генерирует случайные ключи шифрования (включая Fernet-ключ для `HUB_SECRET_KEY`), создаёт папки библиотеки и включает обход таймаута `pypi.org` (Fastly), если сборка образа спотыкается о недоступные IP.
4. **Лаунчер для кастомного пути Docker (`scripts/Start-HomeMusic.bat`):**
   - Умеет запускать Docker Desktop с `D:\Docker\Docker`, если он установлен не на диск `C:\`.

---

## Системные требования

- **ОС:** Windows 10 / 11 (64-bit), встроенный **Edge WebView2 Runtime** (в Windows 11 уже установлен).
- **Виртуализация:** включена в BIOS (`SVM` / `Intel VT-x`).
- **Свободное место:** желательно не меньше 10–15 ГБ на диске, где будут храниться образы Docker и музыка.

---

## Шаг 1. Подготовка (WSL2, Git, Docker Desktop)

1. Откройте PowerShell **от имени администратора** и установите **WSL2** (без лишнего Linux-дистрибутива):

   ```powershell
   wsl --install --no-distribution
   ```

   *(Если Windows попросит перезагрузку для активации компонента `VirtualMachinePlatform` — перезагрузите ПК.)*

2. Установите **Git**:

   ```powershell
   winget install --id Git.Git --exact --location "D:\Git"
   ```

   *(Если места на `C:\` достаточно, флаг `--location` можно убрать.)*

3. Установите **Docker Desktop с WSL2**:
   - **Обычный способ (на диск `C:\`):**
     ```powershell
     winget install --id Docker.DockerDesktop --exact
     ```
   - **Если на `C:\` мало места (установка и данные WSL на `D:\`):**
     Скачайте `Docker Desktop Installer.exe` с [официального сайта](https://docs.docker.com/desktop/setup/install/windows-install/) и запустите в PowerShell от имени администратора:
     ```powershell
     Start-Process -Wait -FilePath ".\Docker Desktop Installer.exe" -ArgumentList `
       "install", "--accept-license", "--backend=wsl-2", `
       "--installation-dir=D:\Docker\Docker", "--wsl-default-data-root=D:\Docker\wsl"
     ```
4. Запустите **Docker Desktop** и дождитесь, пока движок перейдёт в статус *Running*. В настройках **Settings → General** при желании включите *Start Docker Desktop when you sign in to your computer*.

---

## Шаг 2. Установка и запуск сервера HomeMusic

Клонируйте этот репозиторий-обёртку:

```powershell
git clone https://github.com/satlasky/HomeMusic-Desktop.git D:\HomeMusic-Desktop
cd D:\HomeMusic-Desktop
```

### Вариант А. Автоматически (рекомендуется)

Запустите скрипт установки (укажите нужные диски и пути):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\install-server.ps1 `
  -ServerDir "D:\HomeMusic" `
  -MusicDir "D:\Music"
```

Скрипт сам:
- склонирует `https://github.com/justman-1/HomeMusic-public.git` в `D:\HomeMusic`;
- создаст `D:\Music` с подпапками `library`, `staging`, `.trash`, `.backups`;
- создаст `config.yaml` и `.env` с криптостойкими ключами и случайным паролем администратора (выведет логин/пароль в консоль);
- соберёт и запустит контейнеры (`homemusic_navidrome`, `homemusic_hub`, `homemusic_youtube_pot`).

> **Если хотите сразу включить вход по почте и открыть порты в брандмауэре для телефона**, добавьте параметры:
> ```powershell
> powershell -ExecutionPolicy Bypass -File .\scripts\install-server.ps1 `
>   -ServerDir "D:\HomeMusic" -MusicDir "D:\Music" `
>   -SmtpUser "your_mail@gmail.com" -SmtpPassword "abcd efgh ijkl mnop" `
>   -OpenFirewall
> ```
> *(Параметр `-OpenFirewall` требует запуска PowerShell от имени администратора.)*

### Вариант Б. Вручную

1. Склонируйте оригинальный репозиторий и создайте папки музыки:
   ```powershell
   git clone https://github.com/justman-1/HomeMusic-public.git D:\HomeMusic
   cd D:\HomeMusic
   mkdir D:\Music\library, D:\Music\staging, D:\Music\.trash, D:\Music\.backups
   copy config.example.yaml config.yaml
   copy .env.example .env
   ```
2. В файле `.env` заполните:
   - `MUSIC_ROOT=D:\Music`
   - `ND_PASSWORDENCRYPTIONKEY` — случайная строка (например, 32–48 hex-символов, без символа `$`)
   - `NAVIDROME_ADMIN_USER` и `NAVIDROME_ADMIN_PASSWORD` (без символа `$`)
   - `HUB_SECRET_KEY` — ключ Fernet (`44` символа URL-safe base64; можно сгенерировать в PowerShell):
     ```powershell
     $b = New-Object byte[] 32
     [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
     [Convert]::ToBase64String($b).Replace('+','-').Replace('/','_')
     ```
3. Соберите и запустите стек:
   ```powershell
   docker compose up -d --build
   ```

> **Если при сборке `hub` возникает таймаут на `https://pypi.org/simple/hatchling/`:**
> У некоторых провайдеров часть IP-адресов Fastly (`pypi.org`) не отвечает из контейнера. Соберите образ с явной привязкой к рабочему IP (`151.101.128.223`) и затем поднимите стек:
> ```powershell
> docker compose pull --ignore-buildable
> docker build --add-host=pypi.org:151.101.128.223 --add-host=files.pythonhosted.org:151.101.128.223 -t homemusic-hub:local -f hub/Dockerfile .
> docker compose up -d --no-build
> ```

---

## Шаг 3. Первый вход и создание администратора

1. Откройте `http://localhost:4533` (**Navidrome**) и создайте первого пользователя — **с теми же именем и паролем**, которые указаны в `D:\HomeMusic\.env` (`NAVIDROME_ADMIN_USER` и `NAVIDROME_ADMIN_PASSWORD`).
2. После этого откройте `http://localhost:8080` (**Хаб**) и войдите под этими же данными.
3. Проверьте `http://localhost:8080/healthz` — в ответе должно быть `"ok":true,"navidrome":true`.

---

## Шаг 4. Настройка входа и регистрации по почте (Gmail SMTP)

Функция позволяет регистрироваться и входить по email через 6-значный одноразовый код (работает и в браузере, и в настольном приложении).

1. На отдельном или основном аккаунте Gmail включите **двухэтапную проверку**: <https://myaccount.google.com/security>.
2. Создайте **пароль приложения** на странице <https://myaccount.google.com/apppasswords> (название, например, `HomeMusic`) и скопируйте 16 букв.
3. В `D:\HomeMusic\.env` укажите:
   ```env
   SMTP_HOST=smtp.gmail.com
   SMTP_PORT=587
   SMTP_USER=your_mail@gmail.com
   SMTP_PASSWORD=xxxxxxxxxxxxxxxx
   ```
   *(Пароль приложения указывайте без пробелов.)*
4. Примените настройки:
   ```powershell
   cd D:\HomeMusic
   docker compose up -d hub
   ```
5. Проверьте `http://localhost:8080/api/auth/options` — должно появиться `"email_signup":true`, а на экране входа — кнопка **«Регистрация по почте»**.

---

## Шаг 5. Интеграция с Discord и сборка настольного приложения (`HomeMusic.exe`)

### 5.1. Создание Application ID в Discord (1 минута)

1. Откройте [Discord Developer Portal](https://discord.com/developers/applications) и войдите в свой аккаунт.
2. Нажмите **New Application**, введите название **`HomeMusic`** (именно оно отображается в карточке статуса *«Слушает HomeMusic»*) и нажмите **Create**.
3. На вкладке **General Information** скопируйте **Application ID** (длинное число).
4. *(Необязательно:)* на вкладке **Rich Presence → Art Assets** можно загрузить иконку `D:\HomeMusic\web\public\icons\icon-512.png` с именем `homemusic` (приложение умеет автоматически подтягивать обложки треков по HTTPS и без этого).

### 5.2. Сборка `HomeMusic.exe` и создание ярлыка

Visual Studio и `.NET SDK` не требуются — используется встроенный в Windows компилятор `.NET Framework 4.x`, а `Microsoft.Web.WebView2` скрипт скачает с NuGet сам:

```powershell
cd D:\HomeMusic-Desktop
powershell -ExecutionPolicy Bypass -File .\scripts\build-desktop.ps1 `
  -ServerDir "D:\HomeMusic" `
  -DiscordClientId "ВАШ_DISCORD_APPLICATION_ID" `
  -CreateDesktopShortcut
```

После сборки в папке `dist\` появятся `HomeMusic.exe`, необходимые DLL `WebView2` и файл настроек `homemusic.json`, а на рабочем столе — ярлык **«HomeMusic»**.

При следующем изменении настроек (например, чтобы поменять `discordClientId` или `serverDir`) достаточно отредактировать `dist\homemusic.json` без перекомпиляции:

```json
{
  "serverDir": "D:\\HomeMusic",
  "hubUrl": "http://localhost:8080/",
  "dockerExe": "D:\\Docker\\Docker\\resources\\bin\\docker.exe",
  "dockerDesktopExe": "D:\\Docker\\Docker\\Docker Desktop.exe",
  "discordClientId": "1234567890123456789",
  "fallbackCoverUrl": "https://raw.githubusercontent.com/justman-1/HomeMusic-public/master/web/public/icons/icon-512.png",
  "pauseBadgeUrl": "https://raw.githubusercontent.com/satlasky/HomeMusic-Desktop/main/assets/pause.png"
}
```

---

## Шаг 6. Подключение с телефона в домашней сети (по желанию)

1. Узнайте локальный IPv4 компьютера командой `ipconfig` (например, `192.168.1.10`).
2. Если не использовали `-OpenFirewall` на Шаге 2, разрешите входящие подключения на порты `4533` и `8080` в брандмауэре Windows для частной сети (PowerShell от администратора):
   ```powershell
   New-NetFirewallRule -DisplayName "HomeMusic Navidrome (4533)" -Direction Inbound -Protocol TCP -LocalPort 4533 -Action Allow -Profile Private
   New-NetFirewallRule -DisplayName "HomeMusic Hub (8080)" -Direction Inbound -Protocol TCP -LocalPort 8080 -Action Allow -Profile Private
   ```
3. Установите [`HomeMusic.apk`](https://github.com/justman-1/HomeMusic-public/releases/latest/download/HomeMusic.apk) на Android, на первом экране укажите IP ПК (`http://192.168.1.10:4533` и `http://192.168.1.10:8080`) и войдите под своей учётной записью.

---

## Полезные советы и решение проблем

- **Не нажимайте «Run» на отдельных образах в Docker Desktop:** в Docker Desktop запускать отдельные образы (`homemusic-hub:local`) вручную не нужно — весь стек должен работать единым Compose-проектом (`homemusic_hub`, `homemusic_navidrome`, `homemusic_youtube_pot`). Если создался лишний контейнер со случайным именем, удалите его (`docker rm -f <имя>`).
- **Статус в Discord не появляется:**
  - Убедитесь, что клиент Discord запущен на этом же ПК и указан ваш `discordClientId` в `homemusic.json`.
  - В Discord откройте **Настройки пользователя → Конфиденциальность активности** и проверьте, что включена опция **«Показывать текущую активность в качестве статуса»**.
  - Если трек поставлен на паузу, карточка остаётся в профиле со значком `⏸` и замороженной полосой прогресса; при остановке трека (`×`) или выходе через значок в трее (**Закрыть**) статус сразу сбрасывается.
  - При очень быстрых переключениях подряд сам Discord ограничивает частоту `SET_ACTIVITY` (~5 обновлений за 20 секунд, пауза ~15 с при превышении лимита) — подробные тайминги отправки пишутся в `userdata/rpc.log`.
- **Обновление серверной части:**
  ```powershell
  cd D:\HomeMusic
  git pull
  docker compose up -d --build
  docker image prune -f
  ```
- **Быстрое включение / выключение сервера вручную:** используйте `D:\HomeMusic\Start-HomeMusic.bat` (корректно запускает Docker Desktop даже с диска `D:\`).
