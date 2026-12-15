@echo off
setlocal enabledelayedexpansion
chcp 65001 >nul

pushd "%~dp0.."
set "ROOT_DIR=%CD%"
set "INTERACTIVE=1"

if not "%~1"=="" (
    set "INTERACTIVE=0"
    if /i "%~1"=="debug" goto :build_debug
    if /i "%~1"=="debug-run" goto :build_debug_run
    if /i "%~1"=="release" goto :build_release
    if /i "%~1"=="publish" goto :publish_full
    if /i "%~1"=="publish-lite" goto :publish_lite
    echo [错误] 未知参数: %~1
    echo 用法: %~nx0 [debug ^| debug-run ^| release ^| publish ^| publish-lite]
    popd
    exit /b 1
)

:menu
cls
echo ==================================================
echo   ToolHub Desktop 构建与打包发布工具
echo   工作目录: %ROOT_DIR%
echo ==================================================
echo.
echo   [1] Debug 构建 (前端构建 + 后端 Debug + 单元测试)
echo   [2] Debug 构建并启动应用 (build.ps1)
echo   [3] Release 构建 (前端构建 + 后端 Release + 单元测试)
echo   [4] 打包发布 - 完整版 (Release + 内置 Portable Python)
echo   [5] 打包发布 - 精简版 (Release + 不内置 Portable Python)
echo   [0] 退出
echo.
set "CHOICE="
set /p "CHOICE=请选择操作 [0-5]: "
if defined CHOICE set "CHOICE=%CHOICE: =%"

if "%CHOICE%"=="1" goto :build_debug
if "%CHOICE%"=="2" goto :build_debug_run
if "%CHOICE%"=="3" goto :build_release
if "%CHOICE%"=="4" goto :publish_full
if "%CHOICE%"=="5" goto :publish_lite
if "%CHOICE%"=="0" goto :end_ok

echo.
echo [提示] 无效选项，请重新输入...
goto :menu

:build_debug
echo.
echo ==^> 开始 Debug 构建...
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT_DIR%\build.ps1" -NoRun
if errorlevel 1 goto :failed
goto :done

:build_debug_run
echo.
echo ==^> 开始 Debug 构建并启动应用...
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT_DIR%\build.ps1"
if errorlevel 1 goto :failed
goto :done

:build_release
echo.
echo ==^> 构建前端 (npm install ^&^& npm run build)...
pushd "%ROOT_DIR%\frontend"
call npm install
if errorlevel 1 (
    popd
    goto :failed
)
call npm run build
if errorlevel 1 (
    popd
    goto :failed
)
popd

echo.
echo ==^> 构建后端 Release (dotnet build -c Release)...
dotnet build "%ROOT_DIR%\ToolHub.App\ToolHub.App.csproj" -c Release
if errorlevel 1 goto :failed

echo.
echo ==^> 运行后端 Release 单元测试 (dotnet test -c Release)...
dotnet test "%ROOT_DIR%\ToolHub.App.Tests\ToolHub.App.Tests.csproj" -c Release
if errorlevel 1 goto :failed
goto :done

:publish_full
echo.
echo ==^> 开始打包发布 (Release + Portable Python)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT_DIR%\publish.ps1" -Configuration Release -OpenOutput
if errorlevel 1 goto :failed
goto :done

:publish_lite
echo.
echo ==^> 开始打包发布 (Release + 不内置 Portable Python)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT_DIR%\publish.ps1" -Configuration Release -NoBundlePortablePython -OpenOutput
if errorlevel 1 goto :failed
goto :done

:done
echo.
echo ==================================================
echo   [成功] 操作已完成！
echo ==================================================
if "%INTERACTIVE%"=="1" (
    echo.
    pause
    goto :menu
)
popd
exit /b 0

:failed
echo.
echo ==================================================
echo   [失败] 执行过程中发生错误，请检查上方日志。
echo ==================================================
if "%INTERACTIVE%"=="1" (
    echo.
    pause
    goto :menu
)
popd
exit /b 1

:end_ok
popd
exit /b 0
