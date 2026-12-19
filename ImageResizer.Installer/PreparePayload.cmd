@echo off
setlocal
set "llencPayload=%~dp0obj\Payload"
set "llencEditor=%~dp0..\ImageResizer\ImageResizer.csproj"
set "llencConnector=%~dp0..\ImageResizer.Segmentation\ImageResizer.Segmentation.csproj"
set "llencPackages=%~dp0..\ImageResizer.Segmentation\obj\packages"

dotnet build "%llencEditor%" -c Release -o "%llencPayload%" --verbosity minimal
if errorlevel 1 exit /b %errorlevel%

dotnet publish "%llencConnector%" -c Release --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:IncludeDetailedModel=true -p:IncludeInpaintingModels=true "-p:RestorePackagesPath=%llencPackages%" ^
    -o "%llencPayload%\Segmentation" --verbosity minimal
exit /b %errorlevel%
