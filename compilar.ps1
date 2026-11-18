# Compila CajaGigaTech.exe (portable, pide admin) con la marca GigaTech. Salida: Desktop\Release
$p = $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$rel = "C:\Users\Win10\Desktop\Release"
$refs = "/r:System.Management.dll","/r:System.Windows.Forms.dll","/r:System.Drawing.dll","/r:Microsoft.CSharp.dll","/r:System.Core.dll",
        "/r:System.DirectoryServices.dll","/r:System.DirectoryServices.AccountManagement.dll","/r:Microsoft.VisualBasic.dll"
$marca = "/resource:$p\assets\logo_icono.png,logo_icono.png","/resource:$p\assets\logo_gigatech.png,logo_gigatech.png",
         "/resource:$p\assets\Quadrillion-Sb.otf,Quadrillion-Sb.otf","/resource:$p\assets\Arboria-Medium.otf,Arboria-Medium.otf",
         "/resource:$p\CAMBIOS.md,CAMBIOS.md"   # Novedades (GigaBox.cs: Cambios)
$marca += Get-ChildItem "$p\assets\kit\*.png" -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),kit_$($_.Name)" }
$marca += Get-ChildItem "$p\assets\scripts\*.ps1" -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),script_$($_.Name)" }   # herramientas que son scripts (Diagnóstico, Impresoras)
# Calculadora: se vuelve a generar desde su proyecto (versión pequeña que usa el .NET 8 del equipo); si no se puede, se usa la que ya está en assets\apps
$calc = Join-Path (Split-Path $p) "Calculadora\Calculadora.csproj"
if ((Test-Path $calc) -and (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    $tmp = Join-Path $env:TEMP "CajaGigaTech_calc"
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    dotnet publish $calc -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o $tmp --nologo -v q | Out-Null
    if ($LASTEXITCODE -eq 0 -and (Test-Path "$tmp\Calculadora.exe")) {
        New-Item -ItemType Directory -Force "$p\assets\apps" | Out-Null
        Copy-Item "$tmp\Calculadora.exe" "$p\assets\apps\Calculadora.exe" -Force
        Write-Host "Calculadora actualizada desde su proyecto"
    } else { Write-Warning "No se pudo generar la Calculadora: se usa la copia de assets\apps" }
}
$marca += Get-ChildItem "$p\assets\apps\*.exe" -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),app_$($_.Name)" }      # programas nuestros incluidos (Calculadora)
New-Item -ItemType Directory -Force "$p\build" | Out-Null
& $csc /nologo /target:winexe /codepage:65001 /platform:anycpu /win32icon:"$p\icono.ico" /win32manifest:"$p\app.manifest" $refs $marca /out:"$p\build\CajaGigaTech.exe" "$p\Program.cs" "$p\Brand.cs" "$p\InfoHardware.cs" "$p\OfficeRemover.cs" "$p\DiskTools.cs" "$p\DiskHealthView.cs" "$p\Treemap.cs" "$p\FileSearch.cs" "$p\Tools_Base.cs" "$p\ItemsView.cs" "$p\Cards.cs" "$p\Tools_Cards.cs" "$p\Tools_Kit.cs" "$p\Tools_Net.cs" "$p\Tools_Maint.cs" "$p\UninstallWizard.cs" "$p\StartupTools.cs" "$p\Tools_Misc.cs" "$p\Tools_Soporte.cs" "$p\Tools_Seguridad.cs" "$p\Tools_Identidad.cs" "$p\ContextMenu.cs" "$p\Installer.cs" "$p\Tools_Assoc.cs" "$p\Tools_Usb.cs" "$p\LongPaths.cs" "$p\Tools_DrvClean.cs" "$p\AllToolsView.cs" "$p\Tools_Integradas.cs" "$p\GigaBox.cs"
if ($LASTEXITCODE -ne 0) { throw "fallo la compilacion" }
Copy-Item "$p\build\CajaGigaTech.exe" "$rel\CajaGigaTech.exe" -Force
Get-Item "$rel\CajaGigaTech.exe" | Select Name,Length | Format-Table -AutoSize




