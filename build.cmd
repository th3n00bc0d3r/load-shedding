@echo off
rem Rebuilds "Load Shedding.exe". Quit the app from its tray icon first.
cd /d "%~dp0"
rem Do not publish straight to this folder: the SDK skips source files under the publish folder.
dotnet publish src -c Release -o src\bin\publish -v q || exit /b 1
copy /y src\bin\publish\LoadShedding.exe "Load Shedding.exe" >nul
