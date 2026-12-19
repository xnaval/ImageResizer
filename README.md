# Llenç

Llenç és un editor d’imatges per a Windows pensat per retallar, ajustar i preparar fotografies per a la web corporativa i les xarxes socials. La detecció del fons i l’eliminació d’objectes s’executen amb la CPU de l’equip, sense enviar les fotografies a cap servei.

## Funcions

- **Retall i mida.** Retall amb tiradors, zoom amb la roda del ratolí, proporcions predefinides, redreçament, girs i reflexions. També es poden fixar les dimensions en píxels i conservar la proporció.
- **Millora i Estilitza.** Ajustos de llum i color, filtres i comparació amb l’original. U²-Net petit i BiRefNet Lite permeten desenfocar, substituir o fer transparent el fons.
- **Repara.** Selecció rectangular, el·líptica o a mà alçada per aplicar color, pixelat o desenfocament. MI-GAN i LaMa permeten eliminar un objecte i revisar la reconstrucció abans d’aplicar-la.
- **Publica.** Exportació d’una còpia JPEG o WebP amb retall 16:9 o amb la fotografia sencera. La còpia conserva el fitxer original i, per defecte, s’ometen les metadades.
- **Fitxers i historial.** Obertura des del programa o l’Explorador, informació de la imatge, opcions de desament i accions per desfer, refer o restaurar la fotografia.

## Instal·lació

Executa `Llenc-x64.msi` a Windows x64 i tria la carpeta de destinació. L’instal·lador inclou els quatre models locals i SkiaSharp, crea una drecera al menú Inici i registra **Edita amb Llenç** a l’Explorador de Windows. A Windows 11, l’ordre es troba a **Mostra més opcions**.

L’editor necessita **.NET Framework 4.8.1** i els models necessiten el **Microsoft Visual C++ Redistributable v14 x64**. El desament WebP prioritza el codificador de Windows i utilitza SkiaSharp si aquest codificador no està disponible. [Redistribuïble de Visual C++](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist)

## Estructura del repositori

| Ruta | Contingut |
| --- | --- |
| [`ImageResizer.sln`](ImageResizer.sln) | Solució de Visual Studio 2022. |
| [`ImageResizer/`](ImageResizer/) | Editor C# i WPF sobre .NET Framework 4.8.1, amb la interfície i els recursos gràfics. |
| [`ImageResizer.Segmentation/`](ImageResizer.Segmentation/) | Connector .NET 8 x64 que executa els models ONNX amb la CPU. |
| [`ImageResizer.Segmentation/Models/`](ImageResizer.Segmentation/Models/) | Pesos d’U²-Net petit, procedència dels models i llicències. |
| [`ImageResizer.Installer/`](ImageResizer.Installer/) | Projecte `.vdproj`, preparació automàtica dels fitxers i instruccions per generar l’MSI. |
| [`AGENTS.md`](AGENTS.md) | Convencions de codi i documentació del projecte. |

## Compilació

Cal **Visual Studio 2022**, el component de desenvolupament d’escriptori amb .NET, el paquet de destinació de **.NET Framework 4.8.1** i un SDK de .NET compatible amb **.NET 8**. Per generar l’MSI, instal·la també l’extensió [Microsoft Visual Studio Installer Projects 2022](https://marketplace.visualstudio.com/items?itemName=VisualStudioClient.MicrosoftVisualStudio2022InstallerProjects).

### Executa l’editor amb F5

Obre `ImageResizer.sln`, selecciona **Debug | Any CPU** i posa **ImageResizer** com a projecte d’inici. Per provar les funcions d’IA, publica primer el connector i els models al costat de l’executable de depuració. Executa l’ordre des de l’arrel del repositori.

```powershell
dotnet publish .\ImageResizer.Segmentation\ImageResizer.Segmentation.csproj -c Debug --self-contained true -p:IncludeDetailedModel=true -p:IncludeInpaintingModels=true -o .\ImageResizer\bin\Debug\net481\Segmentation
```

### Genera l’MSI x64

Selecciona **Release | x64** i compila **Llenc.Installer**. El resultat es desa a `ImageResizer.Installer\bin\Release\Llenc-x64.msi`. La primera compilació completa restaura les dependències de NuGet i baixa els models grans que faltin a la memòria cau. El projecte verifica els pesos amb SHA-256 i els conserva a `ImageResizer.Segmentation\obj\Models\`. [Instruccions de l’instal·lador](ImageResizer.Installer/README.md)

## Publicació a GitHub

1. **Revisa els fitxers que hi pujaràs.** Inclou el codi font, els projectes, els recursos gràfics i la carpeta `Models`, amb `u2netp.onnx` i els avisos de llicència. El [`.gitignore`](.gitignore) ja exclou `bin/`, `obj/` i `.vs/`. Revisa també qualsevol captura, fotografia de prova o fitxer de configuració local abans d’afegir-lo.
2. **Defineix la llicència del codi.** Si vols distribuir el codi amb permís de reutilització, afegeix un fitxer `LICENSE` amb la llicència que hagis triat. Els avisos dels models i de les biblioteques corresponen a aquests components.
3. **Publica el codi i crea una release.** Puja el repositori revisat a GitHub i crea una release amb una etiqueta que coincideixi amb la versió compilada, com ara `v3.5.0`. Adjunta-hi `Llenc-x64.msi` i indica els requisits, els canvis principals i que l’MSI es distribueix sense signar. L’instal·lador supera el límit de 100 MiB dels fitxers versionats amb Git convencional a GitHub. [Releases de GitHub](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases) · [Límits de fitxers al repositori](https://docs.github.com/en/repositories/working-with-files/managing-large-files/about-large-files-on-github)

## Models i components de tercers

La carpeta [`Models`](ImageResizer.Segmentation/Models/) recull la procedència i els avisos d’U²-Net petit, BiRefNet Lite, MI-GAN i LaMa. L’MSI inclou també els avisos d’ONNX Runtime i SkiaSharp.
