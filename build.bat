@echo off
chcp 65001 >nul
rem ============================================================
rem  桌面时钟 重新打包脚本
rem  需要先安装 .NET 8 SDK：https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0
rem  打包结果：dist\ExamClock.exe（单文件，自带 .NET 运行库）
rem ============================================================
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo.
  echo [错误] 没有找到 .NET 8 SDK。
  echo 请先从 https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0 下载并安装
  echo "SDK 8.0.x - Windows x64"，安装后重新双击本脚本。
  echo.
  pause
  exit /b 1
)

echo 正在打包，第一次需要联网下载依赖，请稍候……
dotnet publish src\ExamClock\ExamClock.csproj -c Release -o dist
if errorlevel 1 (
  echo.
  echo [错误] 打包失败，请把上面的错误信息截图保存。
  pause
  exit /b 1
)

echo.
echo 打包完成：%~dp0dist\ExamClock.exe
pause
