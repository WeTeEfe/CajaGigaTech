# Recolectar Diagnostico.ps1  -  GigaTech
# SOLO LECTURA: junta en un archivo JSON compacto los datos que Claude necesita para las 5 revisiones
# (disco, chequeo general, bateria, pantallazos azules y seguridad). No cambia, instala ni borra nada del equipo.
# Deja  recoleccion_<PC>_<AAAA-MM-DD>.json  junto a este script. Claude lo lee e interpreta (asi se gastan pocos tokens).
# Conviene correrlo como Administrador (SMART, temperaturas y algunos datos de seguridad lo piden).

$ErrorActionPreference = 'SilentlyContinue'
$ProgressPreference = 'SilentlyContinue'
$inicio = Get-Date
$errores = New-Object System.Collections.ArrayList
$esAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

function T($s, $n = 200) {                      # texto en una linea y recortado
    if ($null -eq $s) { return $null }
    $s = ([string]$s -replace '\s+', ' ').Trim()
    if ($s.Length -gt $n) { return $s.Substring(0, $n) + '...' }
    return $s
}
function GB($b) { if ($b) { [math]::Round($b / 1GB, 1) } else { $null } }
function Seccion($nombre, [scriptblock]$codigo) {
    try { & $codigo } catch { [void]$errores.Add("${nombre}: $(T $_.Exception.Message 150)"); $null }
}

Write-Host "Recolectando datos del equipo (solo lectura)... puede tardar 1 o 2 minutos." -ForegroundColor Green
if (-not $esAdmin) { Write-Host "AVISO: no es Administrador; faltaran SMART y temperaturas." -ForegroundColor Yellow }

# ---------------------------------------------------------------- sistema, CPU, RAM, GPU
$sistema = Seccion 'sistema' {
    $cs = Get-CimInstance Win32_ComputerSystem
    $os = Get-CimInstance Win32_OperatingSystem
    $bios = Get-CimInstance Win32_BIOS
    $cpu = @(Get-CimInstance Win32_Processor)[0]
    $mods = @(Get-CimInstance Win32_PhysicalMemory | ForEach-Object {
        [ordered]@{ slot = $_.DeviceLocator; gb = GB $_.Capacity; mhz = $_.Speed; fabricante = T $_.Manufacturer 20 } })
    $temp = $null
    $tz = Get-CimInstance -Namespace root\wmi -ClassName MSAcpi_ThermalZoneTemperature
    if ($tz) { $temp = [math]::Round((($tz | Select-Object -First 1).CurrentTemperature / 10) - 273.15, 0) }
    [ordered]@{
        equipo = "$($cs.Manufacturer) $($cs.Model)".Trim(); nombre_pc = $env:COMPUTERNAME; serie_bios = T $bios.SerialNumber 30
        windows = $os.Caption; version = $os.Version; build = $os.BuildNumber
        ultimo_reinicio = $os.LastBootUpTime.ToString('yyyy-MM-dd HH:mm'); dias_encendido = [math]::Round(((Get-Date) - $os.LastBootUpTime).TotalDays, 1)
        cpu = [ordered]@{ modelo = T $cpu.Name 60; nucleos = $cpu.NumberOfCores; hilos = $cpu.NumberOfLogicalProcessors; uso_pct = $cpu.LoadPercentage; temperatura_c = $temp }
        ram = [ordered]@{ total_gb = GB ($cs.TotalPhysicalMemory); libre_gb = [math]::Round($os.FreePhysicalMemory / 1MB, 1); modulos = $mods }
        gpu = @(Get-CimInstance Win32_VideoController | ForEach-Object { [ordered]@{ modelo = T $_.Name 60; driver = $_.DriverVersion; fecha_driver = if ($_.DriverDate) { $_.DriverDate.ToString('yyyy-MM-dd') } } })
        es_admin = $esAdmin
    }
}

# ---------------------------------------------------------------- discos (SMART + contadores + unidades)
$discos = Seccion 'discos' {
    $fisicos = @(Get-PhysicalDisk | ForEach-Object {
        $c = $_ | Get-StorageReliabilityCounter
        [ordered]@{ numero = $_.DeviceId; modelo = T $_.FriendlyName 50; serie = T $_.SerialNumber 30; tipo = "$($_.MediaType) $($_.BusType)"; gb = GB $_.Size
            salud = "$($_.HealthStatus)"; estado = "$($_.OperationalStatus)"; temperatura_c = $c.Temperature; horas_encendido = $c.PowerOnHours
            errores_lectura = $c.ReadErrorsTotal; errores_lectura_no_corregidos = $c.ReadErrorsUncorrected; desgaste_pct = $c.Wear } })
    $smart = @()
    $datos = @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictData)
    $umbrales = @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictThresholds)
    $estado = @(Get-CimInstance -Namespace root\wmi -ClassName MSStorageDriver_FailurePredictStatus)
    if (-not $datos) { [void]$errores.Add('smart: sin acceso (se necesita Administrador, o el disco no lo informa)') }
    foreach ($d in $datos) {
        $v = $d.VendorSpecific
        $u = ($umbrales | Where-Object { $_.InstanceName -eq $d.InstanceName } | Select-Object -First 1).VendorSpecific
        $p = ($estado | Where-Object { $_.InstanceName -eq $d.InstanceName } | Select-Object -First 1).PredictFailure
        $attrs = @()
        for ($o = 2; $o -lt 362; $o += 12) {
            if ($v[$o] -eq 0) { continue }
            $raw = [int64]0; for ($k = 5; $k -ge 0; $k--) { $raw = $raw * 256 + $v[$o + 5 + $k] }
            $umb = if ($u) { [int]$u[$o + 1] } else { $null }
            $attrs += [ordered]@{ id = '{0:X2}' -f $v[$o]; actual = [int]$v[$o + 3]; peor = [int]$v[$o + 4]; umbral = $umb; bruto = $raw
                bajo_umbral = [bool]($umb -and $umb -gt 0 -and $v[$o + 3] -le $umb) }
        }
        $smart += [ordered]@{ instancia = T $d.InstanceName 90; prediccion_falla = [bool]$p; atributos = $attrs }
    }
    $mapa = @{}; Get-Partition | Where-Object DriveLetter | ForEach-Object { $mapa["$($_.DriveLetter):"] = $_.DiskNumber }
    $unidades = @(Get-CimInstance Win32_LogicalDisk | ForEach-Object {
        [ordered]@{ unidad = $_.DeviceID; tipo = switch ($_.DriveType) { 2 { 'Extraible' } 3 { 'Fija' } 4 { 'Red' } 5 { 'CD/DVD' } default { "$($_.DriveType)" } }
            sistema = $_.FileSystem; total_gb = GB $_.Size; libre_gb = GB $_.FreeSpace; disco_numero = $mapa[$_.DeviceID] } })
    $ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'disk'; Id = 7, 11, 15, 51, 52, 153; StartTime = (Get-Date).AddDays(-120) } -MaxEvents 12 |
        ForEach-Object { [ordered]@{ fecha = $_.TimeCreated.ToString('yyyy-MM-dd HH:mm'); id = $_.Id; mensaje = T $_.Message 220 } })
    [ordered]@{ fisicos = $fisicos; smart = $smart; unidades = $unidades; eventos_disco = $ev }
}

# ---------------------------------------------------------------- bateria
$bateria = Seccion 'bateria' {
    $hay = @(Get-CimInstance Win32_Battery)
    if ($hay.Count -eq 0) { return [ordered]@{ tiene_bateria = $false } }
    $r = [ordered]@{ tiene_bateria = $true; estado_actual = ($hay | Select-Object -First 1).Status; carga_pct = ($hay | Select-Object -First 1).EstimatedChargeRemaining }
    $tmp = Join-Path $env:TEMP ('bat_{0}.xml' -f [guid]::NewGuid().ToString('N'))
    try {
        & powercfg /batteryreport /xml /output $tmp | Out-Null
        if (Test-Path $tmp) {
            [xml]$x = Get-Content $tmp -Raw
            $bats = @($x.SelectNodes("//*[local-name()='Battery'][*[local-name()='DesignCapacity']]") | ForEach-Object {
                $n = $_; $g = { param($t) $e = $n.SelectSingleNode("*[local-name()='$t']"); if ($e) { $e.InnerText } }
                $dis = [double](& $g 'DesignCapacity'); $ful = [double](& $g 'FullChargeCapacity')
                [ordered]@{ fabricante = T (& $g 'Manufacturer') 30; quimica = & $g 'Chemistry'; capacidad_diseno_mwh = $dis; capacidad_plena_mwh = $ful
                    desgaste_pct = if ($dis) { [math]::Round((1 - $ful / $dis) * 100, 1) }; ciclos = & $g 'CycleCount' } })
            $r.baterias = $bats
        }
    } finally { Remove-Item $tmp -Force -ErrorAction SilentlyContinue }
    $r
}

# ---------------------------------------------------------------- eventos criticos y pantallazos azules
$eventos = Seccion 'eventos' {
    $crit = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; Level = 1, 2; StartTime = (Get-Date).AddDays(-30) } -MaxEvents 400 |
        Group-Object { "$($_.ProviderName)|$($_.Id)" } | Sort-Object Count -Descending | Select-Object -First 12 | ForEach-Object {
            $m = $_.Group[0]; [ordered]@{ origen = T $m.ProviderName 40; id = $m.Id; veces = $_.Count; ultima = $m.TimeCreated.ToString('yyyy-MM-dd HH:mm'); mensaje = T $m.Message 180 } })
    $bug = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-WER-SystemErrorReporting'; Id = 1001; StartTime = (Get-Date).AddDays(-120) } -MaxEvents 10 |
        ForEach-Object { [ordered]@{ fecha = $_.TimeCreated.ToString('yyyy-MM-dd HH:mm'); mensaje = T $_.Message 260 } })
    $kp = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-Kernel-Power'; Id = 41; StartTime = (Get-Date).AddDays(-120) } -MaxEvents 10 |
        ForEach-Object { $_.TimeCreated.ToString('yyyy-MM-dd HH:mm') })
    $dumps = @(Get-ChildItem "$env:SystemRoot\Minidump" -Filter *.dmp | Sort-Object LastWriteTime -Descending | Select-Object -First 8 |
        ForEach-Object { [ordered]@{ archivo = $_.Name; fecha = $_.LastWriteTime.ToString('yyyy-MM-dd HH:mm'); kb = [math]::Round($_.Length / 1KB) } })
    $pnp = @(Get-CimInstance Win32_PnPEntity | Where-Object { $_.ConfigManagerErrorCode -ne 0 } | Select-Object -First 12 |
        ForEach-Object { [ordered]@{ dispositivo = T $_.Name 60; codigo_error = $_.ConfigManagerErrorCode } })
    [ordered]@{ criticos_30_dias = $crit; bugcheck = $bug; kernel_power_41 = $kp; minidumps = $dumps; dispositivos_con_error = $pnp }
}

# ---------------------------------------------------------------- seguridad
$seguridad = Seccion 'seguridad' {
    $mp = Get-MpComputerStatus
    $defender = if ($mp) { [ordered]@{ servicio = $mp.AMServiceEnabled; antivirus = $mp.AntivirusEnabled; tiempo_real = $mp.RealTimeProtectionEnabled
        firmas_fecha = if ($mp.AntivirusSignatureLastUpdated) { $mp.AntivirusSignatureLastUpdated.ToString('yyyy-MM-dd') }; firmas_edad_dias = $mp.AntivirusSignatureAge } }
    $av = @(Get-CimInstance -Namespace root\SecurityCenter2 -ClassName AntiVirusProduct | ForEach-Object { [ordered]@{ nombre = $_.displayName; estado = '{0:X6}' -f $_.productState } })
    $fw = @(Get-NetFirewallProfile | ForEach-Object { [ordered]@{ perfil = "$($_.Name)"; activo = [bool]$_.Enabled } })
    $lic = @(Get-CimInstance SoftwareLicensingProduct | Where-Object { $_.Name -like 'Windows*' -and $_.PartialProductKey } | Select-Object -First 2 |
        ForEach-Object { [ordered]@{ producto = T $_.Name 50; licenciado = ($_.LicenseStatus -eq 1); estado_codigo = $_.LicenseStatus } })
    $usuarios = @(Get-LocalUser | ForEach-Object { [ordered]@{ nombre = $_.Name; activo = $_.Enabled; ultimo_acceso = if ($_.LastLogon) { $_.LastLogon.ToString('yyyy-MM-dd') } } })
    $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { T $_.Name 40 })
    $rdp = (Get-ItemProperty 'HKLM:\System\CurrentControlSet\Control\Terminal Server').fDenyTSConnections
    $uac = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System').EnableLUA
    $arranque = @(Get-CimInstance Win32_StartupCommand | Select-Object -First 40 | ForEach-Object { [ordered]@{ nombre = T $_.Name 40; comando = T $_.Command 90 } })
    $claves = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
    $prog = @(Get-ItemProperty $claves | Where-Object { $_.DisplayName -and -not $_.SystemComponent } | Sort-Object DisplayName -Unique |
        ForEach-Object { T ("$($_.DisplayName) $($_.DisplayVersion)") 70 })
    $parches = @(Get-HotFix | Sort-Object InstalledOn -Descending | Select-Object -First 5 | ForEach-Object { [ordered]@{ kb = $_.HotFixID; fecha = if ($_.InstalledOn) { $_.InstalledOn.ToString('yyyy-MM-dd') } } })
    $pend = $null                                                         # actualizaciones pendientes (hasta 60 s; sin internet puede fallar)
    $trabajo = Start-Job { try { $s = New-Object -ComObject Microsoft.Update.Session; $r = $s.CreateUpdateSearcher().Search('IsInstalled=0 and IsHidden=0'); $r.Updates.Count } catch { $null } }
    if (Wait-Job $trabajo -Timeout 60) { $n = @(Receive-Job $trabajo)[0]; if ($null -ne $n) { $pend = [int]$n } } else { Stop-Job $trabajo }
    Remove-Job $trabajo -Force
    [ordered]@{ defender = $defender; antivirus_registrados = $av; firewall = $fw; licencia_windows = $lic; usuarios_locales = $usuarios; administradores = $admins
        escritorio_remoto_abierto = ($rdp -eq 0); uac_activo = ($uac -eq 1); programas_de_inicio = $arranque; actualizaciones_pendientes = $pend
        ultimos_parches = $parches; programas_instalados = $prog }
}

# ---------------------------------------------------------------- salida
$resultado = [ordered]@{
    version = 1; generado = (Get-Date).ToString('yyyy-MM-dd HH:mm'); segundos = [math]::Round(((Get-Date) - $inicio).TotalSeconds)
    sistema = $sistema; discos = $discos; bateria = $bateria; eventos = $eventos; seguridad = $seguridad; errores = @($errores)
}
$dirApp = if ($env:GT_SALIDA) { $env:GT_SALIDA } elseif ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent ([Diagnostics.Process]::GetCurrentProcess().MainModule.FileName) }   # como .exe (ps2exe) no hay $PSScriptRoot
$salida = Join-Path $dirApp ("recoleccion_{0}_{1}.json" -f $env:COMPUTERNAME, (Get-Date -Format 'yyyy-MM-dd'))
$json = $resultado | ConvertTo-Json -Depth 8 -Compress
[IO.File]::WriteAllText($salida, $json, (New-Object Text.UTF8Encoding($false)))
Write-Host ("Listo: {0}  ({1} KB, {2} s)" -f $salida, [math]::Round($json.Length / 1KB), $resultado.segundos) -ForegroundColor Green
if ($errores.Count) { Write-Host ("Avisos: " + ($errores -join ' | ')) -ForegroundColor Yellow }
