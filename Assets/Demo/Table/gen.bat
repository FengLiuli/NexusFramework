@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "CONF_ROOT=%~dp0."
set "WORKSPACE=%~dp0..\..\.."
set "OUTPUT_JSON_DIR=%WORKSPACE%\Assets\Demo\DataGenerated\Luban\Json\GAS"
if not "%~1"=="" set "OUTPUT_JSON_DIR=%~f1"
set "OUTPUT_CODE_DIR=%WORKSPACE%\Assets\Demo\Emberheart\GAS\TableClass"
if not "%~2"=="" set "OUTPUT_CODE_DIR=%~f2"

dotnet "%WORKSPACE%\Tools\Luban\Luban.dll" ^
    -t client ^
    -c cs-simple-json ^
    -d json ^
    --conf "%CONF_ROOT%\luban.conf" ^
    -x "outputCodeDir=%OUTPUT_CODE_DIR%" ^
    -x "outputDataDir=%OUTPUT_JSON_DIR%" ^
    -x l10n.provider=default ^
    -x "l10n.textFile.path=*@%CONF_ROOT%\Datas\l10n.json" ^
    -x l10n.textFile.keyFieldName=key ^
    -x l10n.textFile.languageFieldName=zh ^
    -x l10n.convertTextKeyToValue=1
exit /b %ERRORLEVEL%
