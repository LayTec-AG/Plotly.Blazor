@echo off
rem Raises plotly.js to another version: bundles, generated C# from that version's schema, references in the library.
rem   bump-plotly.bat 4.3.1
rem Afterwards: read the changelog of plotly.js for breaking changes and check "git diff" before committing.
setlocal
cd /d "%~dp0"

set NEW=%~1
powershell -NoProfile -Command "exit -not ('%NEW%' -match '^\d+\.\d+\.\d+$')"
if errorlevel 1 (
    echo Usage: bump-plotly.bat ^<plotly.js version, e.g. 4.3.1^>
    exit /b 1
)

rem the value between the quotes of: private const string VERSION = "x.y.z";
for /f tokens^=2^ delims^=^" %%v in ('findstr /c:"VERSION = " Plotly.Blazor.Generator\Program.cs') do set OLD=%%v
if "%OLD%"=="" (
    echo VERSION not found in Plotly.Blazor.Generator\Program.cs
    exit /b 1
)
echo plotly.js %OLD% -^> %NEW%

rem the version in the generator, the bundle paths and the version the comments were checked against
powershell -NoProfile -Command ^
    "foreach ($f in 'Plotly.Blazor.Generator\Program.cs', 'Plotly.Blazor\PlotlyJsInterop.cs', 'Plotly.Blazor\BinaryDataConverter.cs') {" ^
    "  $t = [IO.File]::ReadAllText($f); $n = $t.Replace('VERSION = \"%OLD%\"', 'VERSION = \"%NEW%\"').Replace('-%OLD%.min.js', '-%NEW%.min.js').Replace('plotly.js %OLD%', 'plotly.js %NEW%');" ^
    "  $bom = ([IO.File]::ReadAllBytes($f))[0] -eq 0xEF;" ^
    "  if ($n -ne $t) { [IO.File]::WriteAllText($f, $n, (New-Object Text.UTF8Encoding($bom))) } }"
if errorlevel 1 exit /b 1

rem the generator downloads the schema and both bundles and writes everything into .\src of its working folder
set WORK=%TEMP%\plotly-bump-%RANDOM%
dotnet build Plotly.Blazor.Generator -c Release -f net10.0 -o "%WORK%" || exit /b 1
pushd "%WORK%"
dotnet Plotly.Blazor.Generator.dll
set GENERATED=%ERRORLEVEL%
popd
if not "%GENERATED%"=="0" (
    echo The generator failed; nothing was copied. Output in %WORK%
    exit /b 1
)

rem the Lib folders hold only generated files: mirror them, so types plotly.js removed go too
for %%d in (AnimationLib ConfigLib LayoutLib Traces) do (
    robocopy "%WORK%\src\%%d" "Plotly.Blazor\%%d" *.cs /MIR /NJH /NJS /NFL /NDL >nul
    if errorlevel 8 exit /b 1
)
for %%f in ("%WORK%\src\*.cs") do copy /y "%%f" Plotly.Blazor\ >nul
copy /y "%WORK%\src\wwwroot\plotly-%NEW%.min.js" Plotly.Blazor\wwwroot\ >nul || exit /b 1
copy /y "%WORK%\src\wwwroot\plotly-basic-%NEW%.min.js" Plotly.Blazor\wwwroot\ >nul || exit /b 1
if not "%OLD%"=="%NEW%" del Plotly.Blazor\wwwroot\plotly-%OLD%.min.js Plotly.Blazor\wwwroot\plotly-basic-%OLD%.min.js 2>nul
rd /s /q "%WORK%"

dotnet test Plotly.Blazor.Tests -f net10.0 || exit /b 1
echo plotly.js %NEW% is in. Check the plotly.js changelog and "git diff".
endlocal
