@echo off
chcp 65001 >nul
setlocal
title HomeMusic

if exist "D:\Docker\Docker\resources\bin\docker.exe" (
  set "PATH=D:\Docker\Docker\resources\bin;%PATH%"
)
cd /d "%~dp0"

docker info >nul 2>&1
if not errorlevel 1 goto run_toggle

echo Docker Desktop не запущен — запускаю...
if exist "D:\Docker\Docker\Docker Desktop.exe" (
  start "" "D:\Docker\Docker\Docker Desktop.exe"
) else if exist "%ProgramFiles%\Docker\Docker\Docker Desktop.exe" (
  start "" "%ProgramFiles%\Docker\Docker\Docker Desktop.exe"
) else (
  echo Не найден Docker Desktop. Запустите его вручную и повторите попытку.
  pause
  exit /b 1
)

set WAITED=0
:wait_docker
timeout /t 5 /nobreak >nul
docker info >nul 2>&1
if not errorlevel 1 goto run_toggle
set /a WAITED+=5
if %WAITED% geq 240 (
  echo Docker Desktop не поднялся за 4 минуты.
  pause
  exit /b 1
)
goto wait_docker

:run_toggle
call "%~dp0HomeMusic.bat"
exit /b %errorlevel%
