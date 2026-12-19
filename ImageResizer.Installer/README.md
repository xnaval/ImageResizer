# Instal·lació de Llenç amb Windows Installer

Obre `ImageResizer.sln` a Visual Studio 2022 amb l’extensió **Microsoft Visual Studio Installer Projects** instal·lada. Selecciona **Release | x64** i compila el projecte **Llenc.Installer**. El fitxer `Llenc-x64.msi` es genera a `ImageResizer.Installer\bin\Release`. [Extensió per a Visual Studio 2022](https://marketplace.visualstudio.com/items?itemName=VisualStudioClient.MicrosoftVisualStudio2022InstallerProjects)

L’instal·lador x64 inclou l’editor i el connector local amb U²-Net petit i BiRefNet Lite per editar el fons, i MI-GAN i LaMa per eliminar objectes. La primera compilació del paquet pot descarregar els pesos de BiRefNet Lite, MI-GAN i LaMa. El projecte en verifica les sumes SHA-256 i conserva els fitxers a `ImageResizer.Segmentation\obj\Models` per reutilitzar-los.

## Instal·la el programa

Executa l’MSI i tria la carpeta a la pantalla de destinació. La ruta proposada és `%ProgramFiles%\Llenc`. Llenç s’instal·la per a tots els usuaris, crea una drecera al menú Inici i registra **Edita amb Llenç** per als formats d’imatge admesos. A Windows 11 aquesta ordre és a **Mostra més opcions**. La signatura de l’MSI està desactivada.

L’editor requereix **.NET Framework 4.8.1**. El motor d’ONNX Runtime requereix el [Microsoft Visual C++ Redistributable v14 x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist). La detecció amb els models instal·lats funciona sense connexió.

L’MSI inclou SkiaSharp x64 per desar WebP en equips sense codificador WIC per a aquest format. A **Publica**, el selector **Format de sortida** permet triar JPEG o WebP.

## Compila des del terminal de Visual Studio

La primera vegada que es compila un projecte `.vdproj` des de la línia d’ordres, pot caldre executar l’eina `DisableOutOfProcBuild.exe` des de la seva carpeta dins de l’extensió. Obre el **Developer Command Prompt** de Visual Studio i executa aquesta ordre des de l’arrel del repositori.

```cmd
devenv.com ImageResizer.sln /Build "Release|x64" /Project ImageResizer.Installer\Llenc.Installer.vdproj
```

Per preparar els fitxers abans d’obrir l’editor del projecte d’instal·lació, pots executar `ImageResizer.Installer\PreparePayload.cmd`.

Quan publiquis una altra versió com a actualització, mantén l’`UpgradeCode` i actualitza la versió i el `ProductCode` del projecte d’instal·lació.

## Prova els models amb F5

Des de l’arrel del repositori, publica el connector al costat de l’executable de depuració.

```powershell
dotnet publish .\ImageResizer.Segmentation\ImageResizer.Segmentation.csproj -c Debug --self-contained true -p:IncludeDetailedModel=true -p:IncludeInpaintingModels=true -o .\ImageResizer\bin\Debug\net481\Segmentation
```

Inicia el projecte **ImageResizer** amb **Debug | Any CPU**. Per provar MI-GAN i LaMa, obre una foto, entra a **Repara**, activa **Edita una zona**, tria **Elimina l’objecte…** i envolta l’objecte. El selector del diàleg permet comprovar els dos resultats abans d’aplicar l’edició.
