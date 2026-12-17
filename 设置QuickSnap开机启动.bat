@echo off
chcp 936 >nul
setlocal enabledelayedexpansion
title QuickSnap 开机启动设置

set "EXE=C:\01.Work\Tools\QuickSnap\QuickSnap.exe"
set "WORKDIR=C:\01.Work\Tools\QuickSnap"
set "LNKNAME=AutoStart-QuickSnap"
set "STARTUP=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup"
set "LNK=%STARTUP%\%LNKNAME%.lnk"

rem 支持命令行直接指定动作：1=启用  2=取消
if /i "%~1"=="1" goto enable
if /i "%~1"=="2" goto remove
if /i "%~1"=="/add" goto enable
if /i "%~1"=="/remove" goto remove

set /a badcount=0

:menu
cls
echo ==================================================
echo    QuickSnap 开机启动设置
echo --------------------------------------------------
call :showstatus
echo --------------------------------------------------
echo    1. 增加开机启动
echo    2. 取消开机启动
echo    0. 退出
echo ==================================================
echo.
set "choice="
set /p "choice=请输入选项数字后回车 [1/2/0]: "
if "%choice%"=="1" goto enable
if "%choice%"=="2" goto remove
if "%choice%"=="0" exit /b 0
set /a badcount+=1
if !badcount! geq 5 (
    echo.
    echo [提示] 连续多次输入无效，程序退出。
    pause
    exit /b 1
)
echo.
echo [提示] 输入无效，请输入 1、2 或 0。
timeout /t 2 >nul
goto menu

rem ---------------- 1. 增加开机启动 ----------------
:enable
cls
echo ==================================================
echo   1. 增加开机启动
echo   程序路径：%EXE%
echo ==================================================
echo.

if not exist "%EXE%" (
    echo [错误] 找不到程序文件：
    echo        %EXE%
    echo.
    echo 请确认 QuickSnap 是否被移动或删除，或修改本文件顶部的 EXE 路径。
    goto backmenu
)

if exist "%LNK%" (
    echo [提示] 开机启动项已存在，将重新覆盖。
    echo.
)

echo 正在创建开机启动快捷方式...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Startup')+'\AutoStart-QuickSnap.lnk');$s.TargetPath='C:\01.Work\Tools\QuickSnap\QuickSnap.exe';$s.WorkingDirectory='C:\01.Work\Tools\QuickSnap';$s.WindowStyle=1;$s.Description='QuickSnap 开机自动启动';$s.Save()"

echo.
if exist "%LNK%" (
    echo [成功] 已设置开机启动，下次登录 Windows 后自动运行。
    echo        快捷方式：%LNK%
) else (
    echo [失败] 未能创建快捷方式，可能被执行策略或安全软件拦截。
    echo        可改用管理员身份运行本文件，或在「设置 - 应用 - 启动」中手动添加。
)
goto backmenu

rem ---------------- 2. 取消开机启动 ----------------
:remove
cls
echo ==================================================
echo   2. 取消开机启动
echo ==================================================
echo.

if exist "%LNK%" (
    del /f /q "%LNK%"
    if exist "%LNK%" (
        echo [失败] 删除快捷方式失败，可能被占用或无权限：
        echo        %LNK%
        echo        可手动到该目录删除，或用管理员身份运行本文件。
        goto backmenu
    )
    echo [成功] 已取消 QuickSnap 的开机启动。
    echo        已删除：%LNK%
) else (
    echo [提示] 未找到开机启动项，可能已经取消过了。
)
goto backmenu

rem ---------------- 状态显示 ----------------
:showstatus
if exist "%LNK%" (
    echo    当前状态：已开启开机启动
) else (
    echo    当前状态：未设置开机启动
)
exit /b 0

rem ---------------- 返回菜单 ----------------
:backmenu
echo.
echo 按任意键返回菜单...
pause >nul
set /a badcount=0
goto menu