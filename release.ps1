# Publica una versión de la Caja (igual que GigaWalls):
#   1. Sube AppInfo.Version en Program.cs (1.30.0 -> 1.30.1, o la que se indique). Antes exige la sección «## X.Y.Z» en CAMBIOS.md.
#   2. Compila (compilar.ps1 -SinCopiar) y revisa que el .exe diga esa versión.
#   3. Copia CajaGigaTech.exe y el lanzador de Windows 7 a Desktop\Release.
#   4. Commit «CajaGigaTech X.Y.Z» + etiqueta vX.Y.Z, push a GitHub (WeTeEfe/CajaGigaTech) y GitHub Release con los .exe:
#      desde ahí se actualizan solas las copias instaladas (Acerca de > Buscar actualizaciones, y cada 6 h).
# Si la compilación falla, la versión vuelve a la anterior y no se toca Release.
# Uso: powershell -ExecutionPolicy Bypass -File release.ps1 [versión]   (o doble clic en release.bat)
param([string]$Version)
$ErrorActionPreference = "Stop"
$p = $PSScriptRoot
$prog = Join-Path $p "Program.cs"
$rel = Join-Path ([Environment]::GetFolderPath("Desktop")) "Release"
$lz = "Abrir Caja (Windows 7).exe"
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Paso($t) { Write-Host "`n=== $t ===" -ForegroundColor Green }
# git y gh escriben avisos y progreso en stderr: con «Stop» PowerShell 5.1 los tomaría como error
function Invoke-Native { $eap = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    $out = & $args[0] $args[1..($args.Count - 1)] 2>&1; $code = $LASTEXITCODE; $ErrorActionPreference = $eap
    $out | ForEach-Object { "$_" } | Where-Object { $_ -notmatch "^warning: in the working copy" }
    if ($code) { throw "$($args -join ' ') falló (código $code)" } }
function Invoke-Repo { Invoke-Native git -C $p @args }

$texto = [IO.File]::ReadAllText($prog)
$patron = 'public const string Version = "(\d+\.\d+\.\d+)";'
$m = [regex]::Match($texto, $patron)
if (-not $m.Success) { throw "No encontré AppInfo.Version en Program.cs" }
$anterior = $m.Groups[1].Value
if (-not $Version) { $v = [version]$anterior; $Version = "$($v.Major).$($v.Minor).$($v.Build + 1)" }
if ($Version -notmatch '^\d+\.\d+\.\d+$' -or [version]$Version -le [version]$anterior) { throw "Versión no válida: $Version (debe ser mayor que $anterior)" }

$cambios = [IO.File]::ReadAllText((Join-Path $p "CAMBIOS.md"))
$sec = [regex]::Match($cambios, "(?ms)^##\s+$([regex]::Escape($Version))\b[^\n]*\n(.*?)(?=^##\s|\z)")
if (-not $sec.Success -or -not $sec.Groups[1].Value.Trim()) { throw "Falta la sección «## $Version» en CAMBIOS.md (lo que cambió en esta versión). Agrégala y vuelve a correr release." }

Paso "Versión $anterior -> $Version"
[IO.File]::WriteAllText($prog, $texto.Replace($m.Value, "public const string Version = `"$Version`";"), $utf8)
try {
    Paso "Compilando"
    & (Join-Path $p "compilar.ps1") -SinCopiar
    $fv = (Get-Item (Join-Path $p "build\CajaGigaTech.exe")).VersionInfo.FileVersion
    if ($fv -ne "$Version.0" -and $fv -ne $Version) { throw "el .exe compilado dice $fv, no $Version" }
} catch {
    [IO.File]::WriteAllText($prog, $texto, $utf8)
    Write-Host "`nNO SE PUBLICÓ: $_. La versión volvió a $anterior y Release quedó como estaba." -ForegroundColor Red
    exit 1
}

Paso "Copiando a Release"
New-Item -ItemType Directory -Force $rel | Out-Null
foreach ($n in "CajaGigaTech.exe", $lz) {
    $dst = Join-Path $rel $n
    try { Copy-Item (Join-Path $p "build\$n") $dst -Force }
    catch { Move-Item $dst "$dst.old" -Force; Copy-Item (Join-Path $p "build\$n") $dst -Force; Remove-Item "$dst.old" -Force -ErrorAction SilentlyContinue }   # la Caja abierta bloquea el .exe
}
Get-Item (Join-Path $rel "CajaGigaTech.exe") | ForEach-Object { "{0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB) }

Paso "Guardando en git"
Invoke-Repo add -A
& git -C $p diff --cached --quiet 2>$null
if ($LASTEXITCODE) {
    $msg = "CajaGigaTech $Version"; if ($env:RELEASE_COAUTOR) { $msg += "`n`n$env:RELEASE_COAUTOR" }   # línea Co-Authored-By opcional
    Invoke-Repo commit -q -m $msg
}
Invoke-Repo tag -f "v$Version"
Invoke-Repo log --oneline -1

Paso "Publicando en GitHub (las copias instaladas se actualizan desde aquí)"
try {
    Invoke-Repo push -q origin main
    Invoke-Repo push -q -f origin "v$Version"
    $notas = Join-Path $p "notas_release.md"
    [IO.File]::WriteAllText($notas, $sec.Groups[1].Value.Trim() + "`n", $utf8)
    try {
        Invoke-Native gh release create "v$Version" (Join-Path $p "build\CajaGigaTech.exe") "$(Join-Path $p "build\$lz")#$lz" `
            -R WeTeEfe/CajaGigaTech --title "Caja de Herramientas $Version" --notes-file $notas --latest
    } finally { Remove-Item $notas -ErrorAction SilentlyContinue }
} catch {
    Write-Host "`nOJO: quedó en Release y en git local, pero NO en GitHub: $_`nCuando se arregle: git push origin main v$Version y gh release create v$Version ..." -ForegroundColor Yellow
    exit 1
}
Write-Host "`nLISTO: Caja de Herramientas $Version publicada y disponible para actualizar." -ForegroundColor Green
