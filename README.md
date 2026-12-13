# HomeMusic Desktop (v0.1)

Простая установка домашнего музыкального сервера [**HomeMusic**](https://github.com/justman-1/HomeMusic-public) (Navidrome + Хаб) на Windows 10/11 — с отдельным приложением для ПК, входом по почте и статусом треков в **Discord** (как у Spotify).

---

## Быстрая установка в 3 шага

### Шаг 1. Скачайте установщик
Перейдите в [**Релиз v0.1**](https://github.com/satlasky/HomeMusic-Desktop/releases/tag/v0.1) и скачайте файл:
- [**HomeMusic-Setup-v0.1.exe**](https://github.com/satlasky/HomeMusic-Desktop/releases/download/v0.1/HomeMusic-Setup-v0.1.exe) — графический мастер установки *(или полный архив [`HomeMusic-Desktop-v0.1.zip`](https://github.com/satlasky/HomeMusic-Desktop/releases/download/v0.1/HomeMusic-Desktop-v0.1.zip))*.

> *Если Windows покажет предупреждение SmartScreen, нажмите **«Подробнее» → «Выполнить в любом случае»** (исходный код открыт в папке `src/`).*

### Шаг 2. Вставьте данные и нажмите «Установить»
1. Запустите `HomeMusic-Setup-v0.1.exe`.
2. Наверху мастер сам проверит **WSL2, Git, Docker Desktop и WebView2**. Если чего-то не хватает — нажмите кнопку **«Доустановить недостающие компоненты»** *(если система попросит перезагрузку для WSL2 — перезагрузите ПК и откройте установщик снова)*.
3. Выберите папки для сервера и музыки *(по умолчанию `D:\HomeMusic` и `D:\Music`, если есть диск `D:`)*.
4. При желании отметьте галочки и вставьте свои данные *(рядом с каждым полем есть кнопка-подсказка со ссылкой)*:
   - **Вход по почте (Gmail):** адрес Gmail + 16-буквенный пароль приложения Google ([создать здесь](https://myaccount.google.com/apppasswords)).
   - **Статус в Discord:** ваш **Application ID** ([создать приложение HomeMusic здесь](https://discord.com/developers/applications)).
5. Нажмите **«Установить HomeMusic»** и дождитесь окончания (~2–4 минуты при первом запуске).

### Шаг 3. Первый вход
1. Нажмите в мастере **«1. Открыть Navidrome (создать админа)»** (`http://localhost:4533`) и зарегистрируйтесь ровно с логином и паролем из установщика *(кнопка «Скопировать логин и пароль» скопирует их в буфер)*.
2. Нажмите **«2. Запустить HomeMusic»** (или откройте ярлык **HomeMusic** на рабочем столе) и войдите.

---

## Что есть в приложении

- **Отдельное окно для ПК (`HomeMusic.exe`) на Edge WebView2:** без лишних вкладок браузера, со своей иконкой и тёмным оформлением.
- **Работа из системного трея:** при сворачивании (`—`) и закрытии окна (`×`) плеер уходит в трей и продолжает играть; полный выход — по правому клику на значок в трее (**«Закрыть»**).
- **Автозапуск сервера:** после перезагрузки ПК `HomeMusic.exe` сам проверит сервер и при необходимости тихо запустит Docker Desktop и контейнеры.
- **Discord Rich Presence (как в Spotify):** показывает `Слушает <Исполнитель>`, обложку (из каталога или iTunes для локальных треков) и живую полосу прогресса; при паузе, остановке `×` и закрытии через трей статус сразу очищается.
- **Удобный установщик для диска `D:\`:** поддерживает установку сервера, музыки, Git и Docker на другой диск, если на `C:\` мало места, и сам обходит частую проблему с таймаутом `pypi.org`.

---

## Подключение с телефона (Android)

1. При установке отметьте **«Открыть доступ с телефона в Wi-Fi»** (или откройте в брандмауэре Windows порты `4533` и `8080`).
2. Установите [`HomeMusic.apk`](https://github.com/justman-1/HomeMusic-public/releases/latest/download/HomeMusic.apk) на телефон.
3. Укажите локальный IP компьютера, который показал установщик после завершения (например, `http://192.168.1.10:4533` и `http://192.168.1.10:8080`), и войдите в свой аккаунт.

---

<details>
<summary><b>Дополнительно: ручная сборка, обновление сервера и решение частых вопросов</b></summary>

### Ручная сборка из исходников
Visual Studio и .NET SDK не нужны — используется встроенный компилятор Windows `.NET Framework 4.x`:
```powershell
git clone https://github.com/satlasky/HomeMusic-Desktop.git D:\HomeMusic-Desktop
cd D:\HomeMusic-Desktop
powershell -ExecutionPolicy Bypass -File .\scripts\install-server.ps1 -ServerDir "D:\HomeMusic" -MusicDir "D:\Music"
powershell -ExecutionPolicy Bypass -File .\scripts\build-desktop.ps1 -ServerDir "D:\HomeMusic" -DiscordClientId "ВАШ_ID" -CreateDesktopShortcut
```

### Обновление серверной части
```powershell
cd D:\HomeMusic
git pull
docker compose up -d --build
docker image prune -f
```

### Полезные подсказки
- **Настройка без пересборки:** `desktop-app\homemusic.json` хранит пути к серверу, Docker и `discordClientId` — его можно править обычным блокнотом.
- **Не запускайте образы в Docker Desktop поодиночке:** весь стек должен работать единым Compose-проектом (`homemusic_hub`, `homemusic_navidrome`, `homemusic_youtube_pot`). Если нужен ручной старт/стоп — используйте `Start-HomeMusic.bat`.
- **Статус в Discord:** убедитесь, что в настройках Discord включена опция **Конфиденциальность активности → «Показывать текущую активность в качестве статуса»**. В локальном протоколе Discord RPC сам Discord ограничивает частоту обновлений (~5 раз за 20 секунд) — клиент группирует частые клики и пишет журнал в `userdata/rpc.log`.

</details>

---

> **Авторские права:** этот репозиторий содержит только оригинальную Windows-обёртку (`src/`), скрипты (`scripts/`) и документацию (`README.md`). Сервер, веб-интерфейс и Android-приложение относятся к проекту [justman-1/HomeMusic-public](https://github.com/justman-1/HomeMusic-public) и скачиваются оттуда при установке.
