# Compila CajaGigaTech.exe (portable, pide admin) con la marca GigaTech. Salida: Desktop\Release
$p = $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$rel = "C:\Users\Win10\Desktop\Release"
$refs = "/r:System.Management.dll","/r:System.Windows.Forms.dll","/r:System.Drawing.dll","/r:Microsoft.CSharp.dll","/r:System.Core.dll",
        "/r:System.DirectoryServices.dll","/r:System.DirectoryServices.AccountManagement.dll","/r:Microsoft.VisualBasic.dll"
$marca = "/resource:$p\assets\logo_icono.png,logo_icono.png","/resource:$p\assets\logo_gigatech.png,logo_gigatech.png",
         "/resource:$p\assets\Quadrillion-Sb.otf,Quadrillion-Sb.otf","/resource:$p\assets\Arboria-Medium.otf,Arboria-Medium.otf"
$marca += Get-ChildItem "$p\assets\kit\*.png" -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),kit_$($_.Name)" }
New-Item -ItemType Directory -Force "$p\build" | Out-Null
& $csc /nologo /target:winexe /codepage:65001 /platform:anycpu /win32icon:"$p\icono.ico" /win32manifest:"$p\app.manifest" $refs $marca /out:"$p\build\CajaGigaTech.exe" "$p\Program.cs" "$p\Brand.cs" "$p\InfoHardware.cs" "$p\OfficeRemover.cs" "$p\DiskTools.cs" "$p\DiskHealthView.cs" "$p\Treemap.cs" "$p\FileSearch.cs" "$p\Tools_Base.cs" "$p\ItemsView.cs" "$p\Cards.cs" "$p\Tools_Cards.cs" "$p\Tools_Kit.cs" "$p\Tools_Net.cs" "$p\Tools_Maint.cs" "$p\UninstallWizard.cs" "$p\StartupTools.cs" "$p\Tools_Misc.cs" "$p\Tools_Soporte.cs" "$p\Tools_Seguridad.cs" "$p\Tools_Identidad.cs" "$p\ContextMenu.cs" "$p\Installer.cs" "$p\Tools_Assoc.cs" "$p\Tools_Usb.cs" "$p\LongPaths.cs" "$p\Tools_DrvClean.cs" "$p\AllToolsView.cs"
if ($LASTEXITCODE -ne 0) { throw "fallo la compilacion" }
Copy-Item "$p\build\CajaGigaTech.exe" "$rel\CajaGigaTech.exe" -Force
Get-Item "$rel\CajaGigaTech.exe" | Select Name,Length | Format-Table -AutoSize




