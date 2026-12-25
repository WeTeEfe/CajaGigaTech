# Compila CajaGigaTech.exe (portable, pide admin) con la marca GigaTech. Salida: Desktop\Release
# -SinCopiar: solo compila en build (para probar sin tocar Release)
param([switch]$SinCopiar)
$p = $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$rel = "C:\Users\Win10\Desktop\Release"
$refs = "/r:System.Management.dll","/r:System.Windows.Forms.dll","/r:System.Drawing.dll","/r:Microsoft.CSharp.dll","/r:System.Core.dll",
        "/r:System.DirectoryServices.dll","/r:System.DirectoryServices.AccountManagement.dll","/r:Microsoft.VisualBasic.dll","/r:System.IO.Compression.dll","/r:WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll","/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll","/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll","/r:System.Xaml.dll","/r:System.Web.Extensions.dll"
$marca = "/resource:$p\assets\logo_icono.png,logo_icono.png","/resource:$p\assets\logo_gigatech.png,logo_gigatech.png",
         "/resource:$p\assets\Quadrillion-Sb.otf,Quadrillion-Sb.otf","/resource:$p\assets\Arboria-Medium.otf,Arboria-Medium.otf",
         "/resource:$p\CAMBIOS.md,CAMBIOS.md","/resource:$p\assets\oui.gz,oui.gz"   # Novedades (GigaBox.cs: Cambios)
$marca += Get-ChildItem "$p\assets\kit\*.png" -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),kit_$($_.Name)" }
$marca += Get-ChildItem "$p\assets\logos\*.png" -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),marca_$($_.Name)" }   # banco de logos: marcas conocidas (Identidad del equipo)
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
# Sensores (Temperaturas y pila): las DLL de assets\sensores van dentro del .exe, comprimidas con gzip
$refs += "/r:$p\assets\sensores\LibreHardwareMonitorLib.dll", "/r:$p\assets\sensores\System.Numerics.Vectors.dll", "/r:System.Numerics.dll"
foreach ($d in Get-ChildItem "$p\assets\sensores\*.dll") {
    $gz = "$p\build\$($d.Name).gz"; $sal = [IO.File]::Create($gz); $z = New-Object IO.Compression.GZipStream($sal, [IO.Compression.CompressionMode]::Compress)
    $b = [IO.File]::ReadAllBytes($d.FullName); $z.Write($b, 0, $b.Length); $z.Close(); $sal.Close()
    $marca += "/resource:$gz,sensor_$($d.Name).gz"
}
& $csc /nologo /target:winexe /codepage:65001 /platform:anycpu /win32icon:"$p\icono.ico" /win32manifest:"$p\app.manifest" $refs $marca /out:"$p\build\CajaGigaTech.exe" "$p\Program.cs" "$p\Brand.cs" "$p\InfoHardware.cs" "$p\OfficeRemover.cs" "$p\DiskTools.cs" "$p\DiskHealthView.cs" "$p\Treemap.cs" "$p\FileIndex.cs" "$p\DesignThumb.cs" "$p\UiWatch.cs" "$p\FileSearch.cs" "$p\Tools_Base.cs" "$p\ItemsView.cs" "$p\Cards.cs" "$p\Tools_Cards.cs" "$p\Tools_Kit.cs" "$p\Tools_Net.cs" "$p\Tools_Ip.cs" "$p\Tools_Maint.cs" "$p\UninstallWizard.cs" "$p\UninstallForm.cs" "$p\LeftoversView.cs" "$p\InstallTracker.cs" "$p\StartupTools.cs" "$p\Tools_Misc.cs" "$p\Tools_Soporte.cs" "$p\Tools_Seguridad.cs" "$p\Tools_Identidad.cs" "$p\ContextMenu.cs" "$p\Installer.cs" "$p\Tools_Assoc.cs" "$p\Tools_Usb.cs" "$p\LongPaths.cs" "$p\Tools_DrvClean.cs" "$p\AllToolsView.cs" "$p\Tools_Integradas.cs" "$p\GigaBox.cs" "$p\Actualizar.cs" "$p\Tools_Optimizar.cs" "$p\Tools_Perfiles.cs" "$p\Tools_Sensores.cs"
if ($LASTEXITCODE -ne 0) { throw "fallo la compilacion" }
if (-not $SinCopiar) { Copy-Item "$p\build\CajaGigaTech.exe" "$rel\CajaGigaTech.exe" -Force }

# Lanzador para Windows 7 (.NET 3.5, viene de fábrica): instala .NET 4.8 desde KitCache si falta y abre la Caja
$csc35 = "C:\Windows\Microsoft.NET\Framework64\v3.5\csc.exe"
$lz = "Abrir Caja (Windows 7).exe"
& $csc35 /nologo /target:winexe /codepage:65001 /platform:anycpu /win32icon:"$p\icono.ico" /win32manifest:"$p\Lanzador7\app.manifest" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /resource:"$p\assets\logo_icono.png,logo_icono.png" /resource:"$p\assets\MicRooCerAut2011.cer,MicRooCerAut2011.cer" `
    /out:"$p\build\$lz" "$p\Lanzador7\Lanzador7.cs"
if ($LASTEXITCODE -ne 0) { throw "fallo la compilacion del lanzador de Windows 7" }
if (-not $SinCopiar) { Copy-Item "$p\build\$lz" "$rel\$lz" -Force }

Get-Item "$p\build\CajaGigaTech.exe", "$p\build\$lz" | Select Name,Length | Format-Table -AutoSize




