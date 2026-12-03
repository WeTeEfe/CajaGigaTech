# Caja de Herramientas · GigaTech

Programa de soporte técnico para Windows (C# WinForms, un solo `.exe` portable que pide administrador): información de hardware, buscador de archivos, salud de disco, desinstalador, reparación de Windows, red, respaldos, kit post-formateo y más.

## Descargar

La última versión está en [Releases](https://github.com/WeTeEfe/CajaGigaTech/releases/latest):

- `CajaGigaTech.exe`: se puede usar portable o instalar en el equipo. La copia instalada se actualiza sola desde aquí (y también desde *Acerca de > Buscar actualizaciones*).
- `Abrir Caja (Windows 7).exe`: lanzador para Windows 7 que instala .NET 4.8 si falta.

## Compilar

`compilar.ps1` usa el `csc.exe` de .NET Framework 4 (C# 5), que viene con Windows. Las fuentes de la marca (`assets/*.otf`) tienen licencia y no están en el repositorio: sin ellas no compila tal cual.

`release.ps1 [versión]` publica una versión nueva: sube la versión, compila, copia a `Desktop\Release`, hace commit y etiqueta, y crea el Release en GitHub con las notas de `CAMBIOS.md`.

© GigaTech
