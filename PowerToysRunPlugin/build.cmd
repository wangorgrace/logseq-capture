@echo off
setlocal
cd /d "%~dp0"
set "PT=%~1"
if "%PT%"=="" set "PT=D:\Program Files\PowerToys"
if not exist "%PT%\Wox.Plugin.dll" set "PT=C:\Program Files\PowerToys"
if not exist "%PT%\Wox.Plugin.dll" (echo PowerToys folder not found; pass it as the first argument & exit /b 1)

set "SDK="
for /f "tokens=1 delims= " %%a in ('dotnet --list-sdks') do set "SDK=%%a"
set "CSC=%ProgramFiles%\dotnet\sdk\%SDK%\Roslyn\bincore\csc.dll"
if not exist "%CSC%" (echo csc.dll not found under %SDK% & exit /b 1)

if not exist out mkdir out
> out\refs.rsp (
  for %%n in (Wox.Plugin System.Runtime System.Private.CoreLib System.Collections System.Linq System.ObjectModel System.Windows.Forms System.Drawing.Common System.Drawing.Primitives System.Text.Json System.Memory System.Runtime.InteropServices System.Threading System.ComponentModel.Primitives System.Collections.Concurrent System.Text.Encodings.Web System.Linq.Expressions System.Private.Windows.Core System.Windows.Extensions System.ComponentModel.TypeConverter) do (
    if exist "%PT%\%%n.dll" echo -r:"%PT%\%%n.dll"
  )
)

dotnet "%CSC%" -nologo -target:library -out:out\LogseqCapture.RunPlugin.dll @out\refs.rsp Main.cs || exit /b 1
copy /y plugin.json out\ >nul
xcopy /y /e /i Images out\Images >nul
echo Built out\LogseqCapture.RunPlugin.dll
echo Install: copy the contents of out\ to "%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run\Plugins\LogseqCapture\" and restart PowerToys Run.
