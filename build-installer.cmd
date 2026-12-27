@echo off
rem Builds dist\LoadSheddingSetup.exe. Needs the .NET 10 SDK and Inno Setup 6.
cd /d "%~dp0"
rem Includes .NET, so people do not have to install it.
if exist src\bin\installer rmdir /s /q src\bin\installer
dotnet publish src -c Release --self-contained true -p:PublishSingleFile=false -p:DebugType=none -o src\bin\installer -v q || exit /b 1
copy /y "%ProgramFiles%\dotnet\ThirdPartyNotices.txt" src\bin\installer\DOTNET-NOTICES.txt >nul || exit /b 1
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" src\LoadShedding.csproj') do set VERSION=%%v
set ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe
if not exist "%ISCC%" set ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe
"%ISCC%" /Qp /DAppVersion=%VERSION% installer\setup.iss
