<#
    Respaldo y restauración de impresoras
    Windows 10/11 x64 - PowerShell 5.1 + WPF, sin módulos externos.

    Uso:   RespaldoImpresoras.ps1              -> abre la ventana
           RespaldoImpresoras.ps1 -Completar   -> (lo usa la tarea programada) completa las USB pendientes

    Compilar a .exe (opcional):
        Invoke-ps2exe .\RespaldoImpresoras.ps1 .\RespaldoImpresoras.exe -noConsole -requireAdmin -STA
#>
param([switch]$Completar)

#region Autoelevación
$exeActual = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
# Si el proceso no es powershell.exe, se está ejecutando como .exe compilado con ps2exe
$esCompilado = ([IO.Path]::GetFileNameWithoutExtension($exeActual) -notmatch '^(powershell|powershell_ise|pwsh)$')
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($Completar) { exit }
    try {
        if ($esCompilado) {
            Start-Process -FilePath $exeActual -Verb RunAs
        } else {
            # Usar siempre PowerShell de 64 bits
            $psExe = "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe"
            if (Test-Path "$env:windir\Sysnative\WindowsPowerShell\v1.0\powershell.exe") { $psExe = "$env:windir\Sysnative\WindowsPowerShell\v1.0\powershell.exe" }
            Start-Process -FilePath $psExe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File `"$PSCommandPath`""
        }
    } catch {
        Add-Type -AssemblyName PresentationFramework
        [void][Windows.MessageBox]::Show('Este programa necesita permisos de administrador.', 'Respaldo de impresoras', 'OK', 'Warning')
    }
    exit
}
#endregion

# Ruta del programa (para copiarlo a la tarea) y carpeta donde está (USB)
$RutaPrograma = if ($esCompilado) { $exeActual } else { $PSCommandPath }
$CarpetaPrograma = Split-Path -Parent $RutaPrograma
# Dentro de la Caja de Herramientas GigaTech: los respaldos van junto a la Caja (no junto a la copia del script)
if ($env:GT_CARPETA -and (Test-Path -LiteralPath $env:GT_CARPETA)) { $CarpetaPrograma = $env:GT_CARPETA }

#region Ícono (impresora GigaTech, .ico en base64 para que el programa sea un solo archivo)
$IconoBase64 = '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'
#endregion

#region Núcleo (se usa en la ventana, en los runspaces de trabajo y en la tarea programada)
$Nucleo = {
    # Impresoras virtuales o que instala su propio programa (Adobe PDF, Nitro...): ocultas por defecto
    $PatronVirtual = 'PDF|XPS Document Writer|OneNote|Fax|Nitro'
    # Impresoras USB pendientes de conectar y tarea que las completa
    $CarpetaPendientes = Join-Path $env:ProgramData 'RespaldoImpresoras'
    $NombreTarea = 'RespaldoImpresoras - Completar USB'

    # --- Mensajes hacia la interfaz (cola compartida) y archivo de log ---
    function Escribir-Log {
        param([string]$Mensaje, [string]$Nivel = 'INFO')
        $linea = '{0:HH:mm:ss} [{1}] {2}' -f (Get-Date), $Nivel, $Mensaje
        $sync.Cola.Enqueue(@{ T = 'log'; Texto = $linea; Nivel = $Nivel })
        if ($sync.ArchivoLog) {
            try { Add-Content -LiteralPath $sync.ArchivoLog -Value $linea -Encoding UTF8 } catch {}
        }
    }
    function Enviar-Progreso([int]$Valor, [int]$Maximo) {
        $sync.Cola.Enqueue(@{ T = 'prog'; Valor = $Valor; Maximo = $Maximo })
    }
    # Tipo: ok, error, aviso, pendiente, proceso, info, neutro
    function Enviar-Estado([string]$Lista, [string]$Nombre, [string]$Estado, [string]$Tipo = 'neutro') {
        $sync.Cola.Enqueue(@{ T = 'estado'; Lista = $Lista; Nombre = $Nombre; Estado = $Estado; Tipo = $Tipo })
    }
    function Enviar-Aviso([string]$Texto) {
        $sync.Cola.Enqueue(@{ T = 'aviso'; Texto = $Texto })
    }

    # Ruta a un ejecutable de System32 evitando la redirección de 32 bits
    function Ruta-Sistema([string]$Exe) {
        $nativo = Join-Path "$env:windir\Sysnative" $Exe
        if (Test-Path $nativo) { $nativo } else { Join-Path "$env:windir\System32" $Exe }
    }

    function Limpiar-NombreArchivo([string]$Nombre) {
        $invalidos = [IO.Path]::GetInvalidFileNameChars()
        $r = -join ($Nombre.ToCharArray() | ForEach-Object { if ($invalidos -contains $_) { '_' } else { $_ } })
        $r = $r.Trim(' .')
        if (-not $r) { $r = 'impresora' }
        $r
    }

    function Version-Driver($Valor) {
        if (-not $Valor) { return '' }
        $v = [uint64]$Valor
        '{0}.{1}.{2}.{3}' -f ($v -shr 48), (($v -shr 32) -band 0xFFFF), (($v -shr 16) -band 0xFFFF), ($v -band 0xFFFF)
    }

    # Mapa puerto USBxxx -> IDs de hardware del dispositivo y si está conectado ahora
    function Obtener-DispositivosUsb {
        $presentes = @{}
        Get-CimInstance Win32_PnPEntity -Filter "DeviceID LIKE 'USBPRINT%'" -ErrorAction SilentlyContinue |
            ForEach-Object { $presentes[$_.DeviceID.ToUpper()] = $true }
        $mapa = @{}
        $base = 'HKLM:\SYSTEM\CurrentControlSet\Enum\USBPRINT'
        if (-not (Test-Path $base)) { return $mapa }
        foreach ($modelo in Get-ChildItem $base -ErrorAction SilentlyContinue) {
            foreach ($inst in Get-ChildItem -LiteralPath $modelo.PSPath -ErrorAction SilentlyContinue) {
                $dp = Get-ItemProperty -LiteralPath (Join-Path $inst.PSPath 'Device Parameters') -ErrorAction SilentlyContinue
                if (-not $dp.PortName) { continue }
                $ids = @((Get-ItemProperty -LiteralPath $inst.PSPath -ErrorAction SilentlyContinue).HardwareID | Where-Object { $_ })
                $presente = [bool]$presentes["USBPRINT\$($modelo.PSChildName)\$($inst.PSChildName)".ToUpper()]
                $previo = $mapa[$dp.PortName]
                if ($previo) {
                    $previo.Ids = @($previo.Ids + $ids | Select-Object -Unique)
                    $previo.Presente = $previo.Presente -or $presente
                } else {
                    $mapa[$dp.PortName] = @{ Ids = $ids; Presente = $presente }
                }
            }
        }
        $mapa
    }

    # Clasifica el puerto y obtiene lo necesario para recrearlo
    function Obtener-InfoPuerto([string]$NombrePuerto, [hashtable]$Usb = @{}) {
        $info = [ordered]@{
            Nombre = $NombrePuerto; Monitor = ''; Tipo = 'Otro'
            Host = ''; Protocolo = ''; Numero = 0; ColaLPR = ''
            SNMP = $false; ComunidadSNMP = ''; IndiceSNMP = 0
            NombreRestaurar = ''; IdsHardware = @()
        }
        $p = Get-PrinterPort -Name $NombrePuerto -ErrorAction SilentlyContinue
        if ($p) { $info.Monitor = [string]$p.PortMonitor }

        if ($p -and $p.CimClass.CimClassName -eq 'MSFT_TcpIpPrinterPort') {
            # Puerto TCP/IP estándar: se recrea igual
            $info.Tipo = 'Red TCP/IP'
            $info.Host = if ($p.PrinterHostAddress) { [string]$p.PrinterHostAddress } else { [string]$p.PrinterHostIP }
            $info.Protocolo = [string]$p.Protocol
            $info.Numero = [int]$p.PortNumber
            $info.ColaLPR = [string]$p.LprQueueName
            $info.SNMP = [bool]$p.SNMPEnabled
            $info.ComunidadSNMP = [string]$p.SNMPCommunity
            $info.IndiceSNMP = [int]$p.SNMPIndex
            $info.NombreRestaurar = $NombrePuerto
        }
        elseif ($NombrePuerto -like 'WSD*' -or $info.Monitor -eq 'WSD Port') {
            $info.Tipo = 'WSD'
        }
        elseif ($NombrePuerto -match '^USB\d+') {
            $info.Tipo = 'USB'
            if ($Usb[$NombrePuerto]) { $info.IdsHardware = @($Usb[$NombrePuerto].Ids) }
        }
        else {
            # Monitor de red de terceros (p. ej. EpsonNet Print Port): buscar la IP en el registro
            $hostRed = ''
            if ($info.Monitor) {
                $clave = "HKLM:\SYSTEM\CurrentControlSet\Control\Print\Monitors\$($info.Monitor)\Ports\$NombrePuerto"
                if (Test-Path -LiteralPath $clave) {
                    $valores = Get-ItemProperty -LiteralPath $clave
                    foreach ($campo in 'PrinterAddress', 'HostAddress', 'IPAddress', 'IpAddress', 'HostName', 'Address') {
                        $val = [string]$valores.$campo
                        if ($val) { $hostRed = $val; break }
                    }
                }
            }
            if (-not $hostRed -and $NombrePuerto -match '(\d{1,3}(\.\d{1,3}){3})') { $hostRed = $Matches[1] }
            if ($hostRed) {
                # Se recreará como puerto TCP/IP estándar RAW 9100 (el monitor original no existirá tras reinstalar)
                $info.Tipo = 'Red TCP/IP'
                $info.Host = $hostRed
                $info.Protocolo = 'RAW'
                $info.Numero = 9100
                $info.SNMP = $true
                $info.ComunidadSNMP = 'public'
                $info.IndiceSNMP = 1
                $info.NombreRestaurar = "IP_$hostRed"
            }
        }
        [pscustomobject]$info
    }

    # Busca el oemXX.inf publicado que corresponde al INF del DriverStore (comparando el contenido)
    function Buscar-Oem([string]$InfPath) {
        if (-not $InfPath -or -not (Test-Path -LiteralPath $InfPath)) { return $null }
        if (-not $script:HashesOem) {
            $script:HashesOem = @{}
            Get-ChildItem "$env:windir\INF\oem*.inf" -ErrorAction SilentlyContinue | ForEach-Object {
                $h = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
                if (-not $script:HashesOem.ContainsKey($h)) { $script:HashesOem[$h] = $_.Name }
            }
        }
        $script:HashesOem[(Get-FileHash -LiteralPath $InfPath -Algorithm SHA256).Hash]
    }

    function Obtener-Impresoras {
        $predeterminadas = @{}
        Get-CimInstance Win32_Printer -ErrorAction SilentlyContinue | ForEach-Object { $predeterminadas[$_.Name] = [bool]$_.Default }
        $drivers = @(Get-PrinterDriver -ErrorAction SilentlyContinue)
        $usb = Obtener-DispositivosUsb
        foreach ($imp in @(Get-Printer -ErrorAction SilentlyContinue)) {
            $drv = $drivers | Where-Object { $_.Name -eq $imp.DriverName -and $_.PrinterEnvironment -eq 'Windows x64' } | Select-Object -First 1
            if (-not $drv) { $drv = $drivers | Where-Object { $_.Name -eq $imp.DriverName } | Select-Object -First 1 }
            $puerto = Obtener-InfoPuerto $imp.PortName $usb
            [pscustomobject]@{
                Nombre           = $imp.Name
                Tipo             = $puerto.Tipo
                Puerto           = $puerto
                Driver           = $imp.DriverName
                DriverObj        = $drv
                Predeterminada   = [bool]$predeterminadas[$imp.Name]
                Virtual          = ($imp.Name -match $PatronVirtual) -or ($imp.DriverName -match $PatronVirtual)
                TipoCola         = [string]$imp.Type
                Compartida       = [bool]$imp.Shared
                NombreCompartido = [string]$imp.ShareName
                Ubicacion        = [string]$imp.Location
                Comentario       = [string]$imp.Comment
            }
        }
    }

    # ======================= Respaldo =======================

    function Respaldar-Impresoras {
        param([string[]]$Nombres, [string]$Destino)

        $dirDrivers = Join-Path $Destino 'Drivers'
        $dirPref = Join-Path $Destino 'Preferencias'
        New-Item -ItemType Directory -Force -Path $dirDrivers, $dirPref | Out-Null

        $pnputil = Ruta-Sistema 'pnputil.exe'
        $rundll = Ruta-Sistema 'rundll32.exe'
        $exportados = @{}   # oemXX.inf -> ruta relativa del INF exportado
        $lista = @(Obtener-Impresoras | Where-Object { $Nombres -contains $_.Nombre })
        $entradas = New-Object System.Collections.ArrayList
        $i = 0
        Enviar-Progreso 0 $lista.Count

        foreach ($imp in $lista) {
            $i++
            $errores = @()
            $avisos = @()
            Enviar-Estado 'R' $imp.Nombre 'Respaldando' 'proceso'
            Escribir-Log "--- [$i/$($lista.Count)] $($imp.Nombre) ($($imp.Tipo), puerto $($imp.Puerto.Nombre)) ---"

            # 1) Paquete de driver
            $d = $imp.DriverObj
            $drv = [ordered]@{
                Nombre      = $imp.Driver
                Fabricante  = if ($d) { [string]$d.Manufacturer } else { '' }
                Version     = if ($d) { Version-Driver $d.DriverVersion } else { '' }
                Entorno     = if ($d) { [string]$d.PrinterEnvironment } else { '' }
                InfOriginal = if ($d -and $d.InfPath) { Split-Path -Leaf $d.InfPath } else { '' }
                Oem         = ''
                Integrado   = $false
                Inf         = ''
            }
            try {
                if (-not $d -or -not $d.InfPath) {
                    $avisos += 'El driver no tiene paquete INF (lo instaló un programa); habrá que reinstalarlo manualmente.'
                    Escribir-Log "Driver '$($imp.Driver)' sin paquete INF: no se puede exportar." 'AVISO'
                }
                else {
                    $oem = Buscar-Oem $d.InfPath
                    if (-not $oem) {
                        $drv.Integrado = $true
                        Escribir-Log "Driver '$($imp.Driver)' es integrado de Windows ($($drv.InfOriginal)); no se exporta."
                    }
                    elseif ($exportados.ContainsKey($oem)) {
                        $drv.Oem = $oem
                        $drv.Inf = $exportados[$oem]
                        Escribir-Log "Driver '$($imp.Driver)' ($oem) ya exportado."
                    }
                    else {
                        $drv.Oem = $oem
                        $carpeta = Join-Path $dirDrivers ([IO.Path]::GetFileNameWithoutExtension($oem))
                        if (Test-Path -LiteralPath $carpeta) { Remove-Item -LiteralPath $carpeta -Recurse -Force }
                        New-Item -ItemType Directory -Force -Path $carpeta | Out-Null
                        Escribir-Log "Exportando driver '$($imp.Driver)' ($oem -> $($drv.InfOriginal))..."
                        $salida = (& $pnputil /export-driver $oem $carpeta 2>&1 | Out-String).Trim()
                        $codigo = $LASTEXITCODE
                        $infExportado = Join-Path $carpeta $drv.InfOriginal
                        if (-not (Test-Path -LiteralPath $infExportado)) {
                            $infExportado = Get-ChildItem -LiteralPath $carpeta -Filter *.inf -Recurse | Select-Object -First 1 -ExpandProperty FullName
                        }
                        if ($codigo -ne 0 -or -not $infExportado) { throw "pnputil falló exportando $oem (código $codigo): $salida" }
                        $drv.Inf = $infExportado.Substring($Destino.TrimEnd('\').Length + 1)
                        $exportados[$oem] = $drv.Inf
                        $tam = (Get-ChildItem -LiteralPath $carpeta -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
                        Escribir-Log ("Driver exportado en {0} ({1:N1} MB)." -f $drv.Inf, $tam)
                    }
                }
            } catch {
                $errores += "Driver: $($_.Exception.Message)"
                Escribir-Log "Error exportando driver: $($_.Exception.Message)" 'ERROR'
            }

            # 2) Preferencias (printui /Ss)
            $relDat = ''
            try {
                $dat = Join-Path $dirPref ((Limpiar-NombreArchivo $imp.Nombre) + '.dat')
                if (Test-Path -LiteralPath $dat) { Remove-Item -LiteralPath $dat -Force }
                $argumentos = 'printui.dll,PrintUIEntry /Ss /q /n "{0}" /a "{1}" d g u' -f $imp.Nombre, $dat
                $p = Start-Process -FilePath $rundll -ArgumentList $argumentos -Wait -PassThru -WindowStyle Hidden
                if (-not (Test-Path -LiteralPath $dat)) { throw "printui no generó el archivo (código $($p.ExitCode))." }
                $relDat = $dat.Substring($Destino.TrimEnd('\').Length + 1)
                Escribir-Log "Preferencias guardadas en $relDat."
            } catch {
                $errores += "Preferencias: $($_.Exception.Message)"
                Escribir-Log "Error guardando preferencias: $($_.Exception.Message)" 'ERROR'
            }

            # 3) Datos del puerto
            if ($imp.Tipo -eq 'Red TCP/IP') {
                $pt = $imp.Puerto
                $detalle = "$($pt.Host):$($pt.Numero) $($pt.Protocolo)"
                if ($pt.Monitor -and $pt.NombreRestaurar -ne $pt.Nombre) { $detalle += " (monitor original '$($pt.Monitor)'; se recreará como TCP/IP estándar '$($pt.NombreRestaurar)')" }
                Escribir-Log "Puerto de red: $detalle"
            }
            elseif ($imp.Tipo -eq 'USB') {
                if ($imp.Puerto.IdsHardware) { Escribir-Log "ID USB: $($imp.Puerto.IdsHardware[0])" }
                else { Escribir-Log 'No se encontró el ID USB del dispositivo.' 'AVISO' }
            }

            [void]$entradas.Add([ordered]@{
                Nombre           = $imp.Nombre
                Tipo             = $imp.Tipo
                Predeterminada   = $imp.Predeterminada
                TipoCola         = $imp.TipoCola
                Compartida       = $imp.Compartida
                NombreCompartido = $imp.NombreCompartido
                Ubicacion        = $imp.Ubicacion
                Comentario       = $imp.Comentario
                Driver           = $drv
                Puerto           = $imp.Puerto
                Preferencias     = $relDat
                Avisos           = @($avisos)
                Errores          = @($errores)
            })

            if ($errores.Count) { Enviar-Estado 'R' $imp.Nombre 'Error' 'error' }
            elseif ($avisos.Count) { Enviar-Estado 'R' $imp.Nombre 'OK, con avisos' 'aviso' }
            else { Enviar-Estado 'R' $imp.Nombre 'Respaldada' 'ok' }
            Enviar-Progreso $i $lista.Count
        }

        # 4) manifest.json
        $so = Get-CimInstance Win32_OperatingSystem
        $manifest = [ordered]@{
            Formato    = 1
            Equipo     = $env:COMPUTERNAME
            Fecha      = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
            Sistema    = "$($so.Caption) $($so.OSArchitecture) (build $($so.BuildNumber))"
            Impresoras = @($entradas)
        }
        $rutaManifest = Join-Path $Destino 'manifest.json'
        [IO.File]::WriteAllText($rutaManifest, ($manifest | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding($false)))
        $conError = @($entradas | Where-Object { $_.Errores.Count }).Count
        Escribir-Log "Respaldo terminado: $($entradas.Count - $conError) correctas, $conError con errores. Manifest: $rutaManifest"
    }

    # ======================= Restauración =======================

    function Leer-Manifest([string]$Carpeta) {
        Get-Content -LiteralPath (Join-Path $Carpeta 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    }

    function Probar-Tcp([string]$Equipo, [int]$Puerto) {
        try {
            $c = New-Object Net.Sockets.TcpClient
            $ar = $c.BeginConnect($Equipo, $Puerto, $null, $null)
            $ok = $ar.AsyncWaitHandle.WaitOne(2000) -and $c.Connected
            $c.Close()
            $ok
        } catch { $false }
    }

    # Instala con pnputil un INF del backup (una sola vez por sesión)
    function Instalar-Inf([string]$Inf) {
        if ($script:InfsInstalados.ContainsKey($Inf)) { return }
        $salida = (& (Ruta-Sistema 'pnputil.exe') /add-driver $Inf /install 2>&1 | Out-String).Trim()
        $codigo = $LASTEXITCODE
        # 0 = correcto, 259 = sin dispositivos que actualizar, 3010 = requiere reinicio
        if ($codigo -notin 0, 259, 3010) { throw "pnputil /add-driver falló (código $codigo): $salida" }
        if ($codigo -eq 3010) { Escribir-Log 'El driver pide reiniciar el equipo al terminar.' 'AVISO' }
        $script:InfsInstalados[$Inf] = $true
    }

    # Instala el paquete del backup y registra el driver en el sistema de impresión
    function Instalar-Driver($e, [string]$Carpeta) {
        $d = $e.Driver
        if ($d.Inf) {
            $inf = Join-Path $Carpeta $d.Inf
            if (-not (Test-Path -LiteralPath $inf)) { throw "No se encuentra $($d.Inf) en el backup." }
            Escribir-Log "Instalando paquete de driver $($d.Inf)..."
            Instalar-Inf $inf
        }
        elseif (-not $d.Integrado -and -not (Get-PrinterDriver -Name $d.Nombre -ErrorAction SilentlyContinue)) {
            throw "El driver '$($d.Nombre)' no está en el backup (lo instaló un programa). Instale el software del fabricante."
        }
        if (-not (Get-PrinterDriver -Name $d.Nombre -ErrorAction SilentlyContinue)) {
            try {
                Add-PrinterDriver -Name $d.Nombre -ErrorAction Stop
            } catch {
                if (-not $d.Inf) { throw "No se pudo registrar el driver '$($d.Nombre)': $($_.Exception.Message)" }
                # Alternativa: printui /ia con el INF del backup
                $a = 'printui.dll,PrintUIEntry /ia /q /m "{0}" /f "{1}"' -f $d.Nombre, (Join-Path $Carpeta $d.Inf)
                Start-Process -FilePath (Ruta-Sistema 'rundll32.exe') -ArgumentList $a -Wait -WindowStyle Hidden
                if (-not (Get-PrinterDriver -Name $d.Nombre -ErrorAction SilentlyContinue)) {
                    throw "No se pudo registrar el driver '$($d.Nombre)': $($_.Exception.Message)"
                }
            }
        }
        Escribir-Log "Driver '$($d.Nombre)' listo."
    }

    # Busca en los INF del backup alguno que declare alguno de los IDs de hardware
    function Buscar-InfPorId([string[]]$Ids, [string]$Carpeta) {
        if ($null -eq $script:IndiceInf) {
            $dir = Join-Path $Carpeta 'Drivers'
            $script:IndiceInf = @(Get-ChildItem -LiteralPath $dir -Recurse -Filter *.inf -ErrorAction SilentlyContinue |
                ForEach-Object { @{ Ruta = $_.FullName; Texto = [IO.File]::ReadAllText($_.FullName) } })
        }
        foreach ($id in @($Ids | Where-Object { $_ -match '\\' })) {
            foreach ($x in $script:IndiceInf) {
                if ($x.Texto.IndexOf($id, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $x.Ruta }
            }
        }
        $null
    }

    # Lee el sistema: impresoras conectadas sin driver -> instala el del backup que les corresponda por ID
    function Instalar-DriversDetectados([string]$Carpeta) {
        $sinDriver = @(Get-CimInstance Win32_PnPEntity -Filter 'ConfigManagerErrorCode = 28' -ErrorAction SilentlyContinue |
            Where-Object { @($_.HardwareID) -match '^(USBPRINT|WSDPRINT|LPTENUM)\\' })
        foreach ($dev in $sinDriver) {
            if ($script:DispositivosVistos.ContainsKey($dev.DeviceID)) { continue }
            $script:DispositivosVistos[$dev.DeviceID] = $true
            $inf = Buscar-InfPorId @($dev.HardwareID) $Carpeta
            if ($inf) {
                Escribir-Log "Impresora conectada sin driver '$($dev.Name)': se instala $(Split-Path -Leaf $inf) del backup."
                $script:InfsInstalados.Remove($inf)
                try { Instalar-Inf $inf } catch { Escribir-Log $_.Exception.Message 'ERROR' }
            } else {
                Escribir-Log "Impresora conectada sin driver '$($dev.Name)' ($(@($dev.HardwareID)[0])): no hay driver para ella en el backup." 'AVISO'
            }
        }
    }

    function Puerto-Activo([string]$Puerto, [hashtable]$Usb) {
        if ($Puerto -match '^USB\d+') { return [bool]($Usb[$Puerto] -and $Usb[$Puerto].Presente) }
        $Puerto -like 'WSD*'
    }

    # Busca la cola que Windows creó al conectar la impresora (USB o WSD)
    function Buscar-Cola($e, [hashtable]$Usadas) {
        $esUsb = $e.Tipo -eq 'USB'
        $patron = if ($esUsb) { '^USB\d+' } else { '^WSD' }
        $colas = @(Get-Printer -ErrorAction SilentlyContinue | Where-Object { $_.PortName -match $patron -and -not $Usadas.ContainsKey($_.Name) })
        if (-not $colas) { return $null }
        $usb = if ($esUsb) { Obtener-DispositivosUsb } else { @{} }
        $activas = @($colas | Where-Object { Puerto-Activo $_.PortName $usb })

        # 1) Por driver (prefiere la que ya tiene el nombre original)
        $c = $activas | Where-Object { $_.DriverName -eq $e.Driver.Nombre } | Sort-Object { $_.Name -ne $e.Nombre } | Select-Object -First 1
        if ($c) { return $c }

        # 2) Por ID de hardware: Windows le puso otro driver -> se cambia al del backup
        if ($esUsb -and $e.Puerto.IdsHardware) {
            foreach ($c in $activas) {
                $ids = @($usb[$c.PortName].Ids)
                if (@($ids | Where-Object { @($e.Puerto.IdsHardware) -contains $_ }).Count) {
                    Escribir-Log "La cola '$($c.Name)' corresponde al dispositivo por ID, pero usa '$($c.DriverName)'; se cambia a '$($e.Driver.Nombre)'."
                    Set-Printer -Name $c.Name -DriverName $e.Driver.Nombre -ErrorAction Stop
                    return Get-Printer -Name $c.Name
                }
            }
        }
        $null
    }

    # Espera (polling cada 2 s) a que Windows cree la cola. Devuelve la cola, 'saltada' o 'tiempo'
    function Esperar-Cola($e, [int]$Timeout, [hashtable]$Usadas, [string]$Carpeta) {
        $sync.Saltar = $false
        if ($e.Tipo -eq 'USB') { Enviar-Aviso "Conecte '$($e.Nombre)' por USB y enciéndala." }
        else { Enviar-Aviso "Encienda '$($e.Nombre)' (red WSD) y espere a que Windows la detecte." }
        $limite = (Get-Date).AddSeconds($Timeout)
        $vuelta = 0
        try {
            while ($true) {
                if ($sync.Saltar) { return 'saltada' }
                $cola = Buscar-Cola $e $Usadas
                if ($cola) { return $cola }
                if ((Get-Date) -gt $limite) { return 'tiempo' }
                if ($vuelta % 3 -eq 0) { Instalar-DriversDetectados $Carpeta }
                $vuelta++
                Start-Sleep -Seconds 2
            }
        } finally { Enviar-Aviso '' }
    }

    # Renombra la cola al nombre original y elimina duplicados sin puerto activo. Devuelve el nombre final
    function Ajustar-Cola($Cola, $e) {
        $original = $e.Nombre
        $usb = Obtener-DispositivosUsb
        $patronCopia = '^' + [regex]::Escape($original) + ' \((Copia|Copy) \d+\)$'
        $otras = @(Get-Printer -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne $Cola.Name -and ($_.Name -eq $original -or $_.Name -match $patronCopia) })
        foreach ($o in $otras) {
            if (Puerto-Activo $o.PortName $usb) {
                Escribir-Log "Se conserva '$($o.Name)' (puerto $($o.PortName) activo)." 'AVISO'
            } else {
                Remove-Printer -Name $o.Name -ErrorAction Stop
                Escribir-Log "Eliminado duplicado '$($o.Name)' (puerto $($o.PortName) sin dispositivo)."
            }
        }
        if ($Cola.Name -eq $original) { return $original }
        if (Get-Printer -Name $original -ErrorAction SilentlyContinue) {
            Escribir-Log "Ya existe '$original' con puerto activo; la nueva queda como '$($Cola.Name)'." 'AVISO'
            return $Cola.Name
        }
        Rename-Printer -Name $Cola.Name -NewName $original -ErrorAction Stop
        Escribir-Log "Cola '$($Cola.Name)' renombrada a '$original'."
        $original
    }

    function Completar-Datos([string]$Nombre, $e) {
        $prm = @{}
        if ($e.Ubicacion) { $prm.Location = $e.Ubicacion }
        if ($e.Comentario) { $prm.Comment = $e.Comentario }
        if ($prm.Count) { Set-Printer -Name $Nombre @prm -ErrorAction SilentlyContinue }
    }

    # Red: crea el puerto TCP/IP y la impresora con el nombre original
    function Restaurar-Red($e) {
        if (Get-Printer -Name $e.Nombre -ErrorAction SilentlyContinue) {
            Escribir-Log "'$($e.Nombre)' ya existe; se conserva su puerto y driver."
            return $e.Nombre
        }
        $p = $e.Puerto
        $nombrePuerto = if ($p.NombreRestaurar) { $p.NombreRestaurar } else { "IP_$($p.Host)" }
        if (-not (Probar-Tcp $p.Host $p.Numero)) {
            Escribir-Log "$($p.Host):$($p.Numero) no responde (¿impresora apagada o en otra red?). Se crea igual." 'AVISO'
        }
        if (Get-PrinterPort -Name $nombrePuerto -ErrorAction SilentlyContinue) {
            Escribir-Log "El puerto $nombrePuerto ya existe; se usa."
        } else {
            $prm = @{ Name = $nombrePuerto; ErrorAction = 'Stop' }
            if ($p.Protocolo -eq 'LPR') {
                $prm.LprHostAddress = $p.Host
                $prm.LprQueueName = $p.ColaLPR
            } else {
                $prm.PrinterHostAddress = $p.Host
                $prm.PortNumber = [uint32]$p.Numero
            }
            if ($p.SNMP -and $p.IndiceSNMP) {
                $prm.SNMP = [uint32]$p.IndiceSNMP
                $prm.SNMPCommunity = $p.ComunidadSNMP
            }
            Add-PrinterPort @prm
            Escribir-Log "Puerto TCP/IP creado: $nombrePuerto -> $($p.Host):$($p.Numero) $($p.Protocolo)"
        }
        Add-Printer -Name $e.Nombre -DriverName $e.Driver.Nombre -PortName $nombrePuerto -ErrorAction Stop
        Completar-Datos $e.Nombre $e
        Escribir-Log "Impresora '$($e.Nombre)' creada."
        $e.Nombre
    }

    # Otros puertos: solo si el puerto ya existe en el sistema
    function Restaurar-Otro($e) {
        if (Get-Printer -Name $e.Nombre -ErrorAction SilentlyContinue) {
            Escribir-Log "'$($e.Nombre)' ya existe; se conserva."
            return $e.Nombre
        }
        if (-not (Get-PrinterPort -Name $e.Puerto.Nombre -ErrorAction SilentlyContinue)) {
            throw "El puerto '$($e.Puerto.Nombre)' no existe (lo crea el programa de esa impresora)."
        }
        Add-Printer -Name $e.Nombre -DriverName $e.Driver.Nombre -PortName $e.Puerto.Nombre -ErrorAction Stop
        Completar-Datos $e.Nombre $e
        Escribir-Log "Impresora '$($e.Nombre)' creada en el puerto $($e.Puerto.Nombre)."
        $e.Nombre
    }

    function Aplicar-Preferencias([string]$Nombre, $e, [string]$Carpeta) {
        if (-not $e.Preferencias) { Escribir-Log 'El backup no tiene preferencias para esta impresora.' 'AVISO'; return }
        $dat = Join-Path $Carpeta $e.Preferencias
        if (-not (Test-Path -LiteralPath $dat)) { throw "No se encuentra $($e.Preferencias)." }
        $a = 'printui.dll,PrintUIEntry /Sr /q /n "{0}" /a "{1}" d g u' -f $Nombre, $dat
        $p = Start-Process -FilePath (Ruta-Sistema 'rundll32.exe') -ArgumentList $a -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode) { throw "printui /Sr devolvió el código $($p.ExitCode)." }
        Escribir-Log 'Preferencias aplicadas.'
    }

    function Poner-Predeterminada([string]$Nombre) {
        # Desactiva "Permitir que Windows administre la impresora predeterminada", si no Windows la cambia solo
        Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Windows' -Name LegacyDefaultPrinterMode -Value 1 -Type DWord
        $filtro = "Name='{0}'" -f ($Nombre -replace '\\', '\\' -replace "'", "\'")
        $imp = Get-CimInstance Win32_Printer -Filter $filtro
        if (-not $imp) { throw "No se encontró '$Nombre' para hacerla predeterminada." }
        $r = Invoke-CimMethod -InputObject $imp -MethodName SetDefaultPrinter
        if ($r.ReturnValue -ne 0) { throw "SetDefaultPrinter devolvió $($r.ReturnValue)." }
        Escribir-Log "'$Nombre' establecida como predeterminada."
    }

    # ---------- Pendientes (USB no conectadas) y tarea programada ----------

    function Leer-Pendientes {
        $archivo = Join-Path $CarpetaPendientes 'pendientes.json'
        if (-not (Test-Path -LiteralPath $archivo)) { return @() }
        @(Get-Content -LiteralPath $archivo -Raw -Encoding UTF8 | ConvertFrom-Json)
    }

    function Guardar-Pendientes($Lista) {
        $archivo = Join-Path $CarpetaPendientes 'pendientes.json'
        [IO.File]::WriteAllText($archivo, (ConvertTo-Json -InputObject @($Lista) -Depth 6), (New-Object Text.UTF8Encoding($false)))
    }

    # Crea la tarea oculta que se ejecuta al iniciar sesión y al conectar un dispositivo nuevo
    function Registrar-Tarea([string]$Programa) {
        $ps = "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe"
        $esScript = $Programa -like '*.ps1'
        $cmd = if ($esScript) { "`"$ps`" -NoProfile -ExecutionPolicy Bypass -STA -File `"$Programa`" -Completar" } else { "`"$Programa`" -Completar" }
        $wscript = "$env:windir\System32\wscript.exe"
        if (Test-Path $wscript) {
            # wscript lanza el programa sin mostrar ninguna ventana
            $vbs = Join-Path $CarpetaPendientes 'completar.vbs'
            Set-Content -LiteralPath $vbs -Value ('CreateObject("WScript.Shell").Run "{0}", 0, False' -f $cmd.Replace('"', '""')) -Encoding Ascii
            $exe = $wscript
            $argumentos = "`"$vbs`""
        } elseif ($esScript) {
            $exe = $ps
            $argumentos = "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File `"$Programa`" -Completar"
        } else {
            $exe = $Programa
            $argumentos = '-Completar'
        }
        $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $consulta = '<QueryList><Query Id="0" Path="Microsoft-Windows-Kernel-PnP/Configuration"><Select Path="Microsoft-Windows-Kernel-PnP/Configuration">*[System[(EventID=400)]]</Select></Query></QueryList>'
        $xml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Configura las impresoras USB restauradas cuando se conectan. Se elimina sola al terminar.</Description></RegistrationInfo>
  <Triggers>
    <LogonTrigger><Enabled>true</Enabled><UserId>$sid</UserId><Delay>PT20S</Delay></LogonTrigger>
    <EventTrigger><Enabled>true</Enabled><Subscription>$([Security.SecurityElement]::Escape($consulta))</Subscription></EventTrigger>
  </Triggers>
  <Principals><Principal id="Author"><UserId>$sid</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>true</StartWhenAvailable>
    <Hidden>true</Hidden>
    <ExecutionTimeLimit>PT15M</ExecutionTimeLimit>
    <Enabled>true</Enabled>
  </Settings>
  <Actions Context="Author"><Exec><Command>$([Security.SecurityElement]::Escape($exe))</Command><Arguments>$([Security.SecurityElement]::Escape($argumentos))</Arguments></Exec></Actions>
</Task>
"@
        $tmp = Join-Path $CarpetaPendientes 'tarea.xml'
        [IO.File]::WriteAllText($tmp, $xml, [Text.Encoding]::Unicode)
        $salida = (& (Ruta-Sistema 'schtasks.exe') /Create /TN $NombreTarea /XML $tmp /F 2>&1 | Out-String).Trim()
        $codigo = $LASTEXITCODE
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
        if ($codigo -ne 0) { throw "No se pudo crear la tarea programada: $salida" }
    }

    # Guarda las USB pendientes en ProgramData (con sus preferencias y una copia del programa) y crea la tarea
    function Registrar-Pendientes($Entradas, [string]$Carpeta, [string]$Programa, [bool]$Predeterminada) {
        New-Item -ItemType Directory -Force -Path (Join-Path $CarpetaPendientes 'Preferencias') | Out-Null
        $lista = @(Leer-Pendientes)
        foreach ($e in $Entradas) {
            $lista = @($lista | Where-Object { $_.Nombre -ne $e.Nombre })
            if ($e.Preferencias) {
                Copy-Item -LiteralPath (Join-Path $Carpeta $e.Preferencias) -Destination (Join-Path $CarpetaPendientes $e.Preferencias) -Force
            }
            $lista += [pscustomobject][ordered]@{
                Nombre         = $e.Nombre
                Tipo           = $e.Tipo
                Driver         = [pscustomobject]@{ Nombre = $e.Driver.Nombre }
                Puerto         = [pscustomobject]@{ Nombre = $e.Puerto.Nombre; IdsHardware = @($e.Puerto.IdsHardware) }
                Preferencias   = $e.Preferencias
                Predeterminada = ($Predeterminada -and $e.Predeterminada)
                Desde          = (Get-Date).ToString('yyyy-MM-dd HH:mm')
            }
        }
        Guardar-Pendientes $lista
        $copia = Join-Path $CarpetaPendientes (Split-Path -Leaf $Programa)
        if ($Programa -ne $copia) { Copy-Item -LiteralPath $Programa -Destination $copia -Force }
        Registrar-Tarea $copia
        # Primera pasada inmediata: atrapa las que se conectaron mientras se restauraba
        & (Ruta-Sistema 'schtasks.exe') /Run /TN $NombreTarea 2>&1 | Out-Null
    }

    # Borra la tarea y los archivos (deja solo el log)
    function Quitar-Pendientes {
        & (Ruta-Sistema 'schtasks.exe') /Delete /TN $NombreTarea /F 2>&1 | Out-Null
        if (Test-Path -LiteralPath $CarpetaPendientes) {
            Get-ChildItem -LiteralPath $CarpetaPendientes | Where-Object { $_.Name -ne 'completar.log' } |
                Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
            # La copia del .exe en uso no se puede borrar a sí misma: se borra unos segundos después de cerrar
            foreach ($resto in @(Get-ChildItem -LiteralPath $CarpetaPendientes -Filter '*.exe' -ErrorAction SilentlyContinue)) {
                Start-Process -FilePath "$env:windir\System32\cmd.exe" -WindowStyle Hidden `
                    -ArgumentList "/c ping -n 6 127.0.0.1 >nul & del /f /q `"$($resto.FullName)`""
            }
        }
    }

    function Notificar([string]$Titulo, [string]$Texto, [string]$Icono = 'Info') {
        try {
            Add-Type -AssemblyName System.Windows.Forms, System.Drawing
            $n = New-Object Windows.Forms.NotifyIcon
            try { $n.Icon = New-Object Drawing.Icon((New-Object IO.MemoryStream(, [Convert]::FromBase64String($IconoBase64))), 32, 32) }
            catch { $n.Icon = [Drawing.SystemIcons]::Information }
            $n.Text = 'GigaTech - Respaldo de impresoras'
            $n.Visible = $true
            $n.ShowBalloonTip(8000, $Titulo, $Texto, $Icono)
            Start-Sleep -Seconds 6
            $n.Dispose()
        } catch {}
    }

    # Modo tarea: busca durante 2 minutos las USB pendientes ya conectadas y las termina de configurar
    function Completar-Pendientes {
        $lista = @(Leer-Pendientes)
        if (-not $lista.Count) { Quitar-Pendientes; return }
        Escribir-Log "Tarea iniciada: $($lista.Count) pendiente(s)."
        $usadas = @{}
        $limite = (Get-Date).AddMinutes(2)
        while ($lista.Count -and (Get-Date) -lt $limite) {
            $quedan = @()
            foreach ($e in $lista) {
                $cola = $null
                try { $cola = Buscar-Cola $e $usadas } catch { Escribir-Log $_.Exception.Message 'ERROR' }
                if (-not $cola) { $quedan += $e; continue }
                try {
                    Escribir-Log "Detectada '$($e.Nombre)': cola '$($cola.Name)' en $($cola.PortName)."
                    $nombre = Ajustar-Cola $cola $e
                    $usadas[$nombre] = $true
                    Aplicar-Preferencias $nombre $e $CarpetaPendientes
                    if ($e.Predeterminada) { Poner-Predeterminada $nombre }
                    Escribir-Log "'$nombre' completada."
                    Notificar 'Impresora lista' "$nombre quedó instalada y configurada."
                } catch {
                    Escribir-Log "Error completando '$($e.Nombre)': $($_.Exception.Message)" 'ERROR'
                    Notificar 'Impresora con problemas' "$($e.Nombre): $($_.Exception.Message)" 'Warning'
                }
            }
            $lista = $quedan
            Guardar-Pendientes $lista
            if ($lista.Count) { Start-Sleep -Seconds 3 }
        }
        if (-not $lista.Count) {
            Escribir-Log 'No quedan pendientes: se elimina la tarea.'
            Quitar-Pendientes
        }
    }

    function Restaurar-Impresoras {
        param([string]$Carpeta, [string[]]$Nombres, [int]$TimeoutUsb, [bool]$Predeterminada, [string]$Programa)

        $script:InfsInstalados = @{}
        $script:IndiceInf = $null
        $script:DispositivosVistos = @{}
        $m = Leer-Manifest $Carpeta
        # Primero las de red y otras; al final las que requieren conectar el equipo
        $lista = @(@($m.Impresoras) | Where-Object { $Nombres -contains $_.Nombre } |
            Sort-Object { if ($_.Tipo -in 'USB', 'WSD') { 1 } else { 0 } })
        $total = $lista.Count * 2
        $paso = 0
        Enviar-Progreso 0 $total

        # Fase 1: drivers de todas (así, al conectar una USB, Windows ya encuentra el suyo)
        $driverOk = @{}
        foreach ($e in $lista) {
            Escribir-Log "--- Driver de $($e.Nombre) ---"
            Enviar-Estado 'S' $e.Nombre 'Instalando driver' 'proceso'
            try {
                Instalar-Driver $e $Carpeta
                $driverOk[$e.Nombre] = $true
                Enviar-Estado 'S' $e.Nombre 'Driver instalado' 'info'
            } catch {
                Escribir-Log "Error con el driver de '$($e.Nombre)': $($_.Exception.Message)" 'ERROR'
                Enviar-Estado 'S' $e.Nombre 'Error' 'error'
            }
            $paso++; Enviar-Progreso $paso $total
        }
        Instalar-DriversDetectados $Carpeta

        # Fase 2: colas, preferencias y predeterminada
        $usadas = @{}
        $pendientes = New-Object System.Collections.ArrayList
        foreach ($e in $lista) {
            $paso++
            if (-not $driverOk[$e.Nombre]) { Enviar-Progreso $paso $total; continue }
            Escribir-Log "--- $($e.Nombre) ($($e.Tipo)) ---"
            try {
                $nombre = $null
                if ($e.Tipo -eq 'Red TCP/IP') {
                    $nombre = Restaurar-Red $e
                }
                elseif ($e.Tipo -in 'USB', 'WSD') {
                    $r = Buscar-Cola $e $usadas
                    if (-not $r -and $TimeoutUsb -gt 0) {
                        Enviar-Estado 'S' $e.Nombre 'Esperando conexión' 'aviso'
                        $r = Esperar-Cola $e $TimeoutUsb $usadas $Carpeta
                    }
                    if ($r -and $r -isnot [string]) {
                        Escribir-Log "Cola detectada: '$($r.Name)' en $($r.PortName)."
                        $nombre = Ajustar-Cola $r $e
                    } else {
                        [void]$pendientes.Add($e)
                        Enviar-Estado 'S' $e.Nombre 'Pendiente de conectar' 'pendiente'
                        Escribir-Log "'$($e.Nombre)' queda pendiente: se configurará sola al conectarla."
                    }
                }
                else {
                    $nombre = Restaurar-Otro $e
                }
                if ($nombre) {
                    $usadas[$nombre] = $true
                    Aplicar-Preferencias $nombre $e $Carpeta
                    if ($Predeterminada -and $e.Predeterminada) { Poner-Predeterminada $nombre }
                    Enviar-Estado 'S' $e.Nombre 'Lista' 'ok'
                }
            } catch {
                Escribir-Log "Error con '$($e.Nombre)': $($_.Exception.Message)" 'ERROR'
                Enviar-Estado 'S' $e.Nombre 'Error' 'error'
            }
            Enviar-Progreso $paso $total
        }

        # Las USB no conectadas quedan a cargo de la tarea programada
        if ($pendientes.Count) {
            try {
                Registrar-Pendientes $pendientes $Carpeta $Programa $Predeterminada
                Escribir-Log "Tarea '$NombreTarea' creada: $($pendientes.Count) impresora(s) se configurarán solas al conectarlas (puede retirar el USB)."
            } catch {
                Escribir-Log "No se pudieron dejar pendientes: $($_.Exception.Message)" 'ERROR'
                foreach ($e in $pendientes) { Enviar-Estado 'S' $e.Nombre 'Error' 'error' }
            }
        }
        Escribir-Log 'Restauración terminada.'
    }
}
#endregion

$sync = [hashtable]::Synchronized(@{
    Cola       = New-Object 'System.Collections.Concurrent.ConcurrentQueue[object]'
    ArchivoLog = $null
    Saltar     = $false
})
. $Nucleo

#region Modo tarea programada (sin ventana)
if ($Completar) {
    New-Item -ItemType Directory -Force -Path $CarpetaPendientes | Out-Null
    $sync.ArchivoLog = Join-Path $CarpetaPendientes 'completar.log'
    try { Completar-Pendientes } catch { Escribir-Log "Error: $($_.Exception.Message)" 'ERROR' }
    exit
}
#endregion

#region Interfaz
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml

# Tema: sigue la configuración de Windows (claro/oscuro)
function Detectar-TemaOscuro {
    try { (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' -Name AppsUseLightTheme -ErrorAction Stop).AppsUseLightTheme -eq 0 }
    catch { $false }
}
$TemaOscuro = Detectar-TemaOscuro

$paleta = if ($TemaOscuro) {
    @{ Bg = '#1F1F1F'; Lateral = '#191919'; Sup = '#2B2B2B'; SupHover = '#323232'; Borde = '#3B3B3B'
       Texto = '#F5F5F5'; Tenue = '#A8A8A8'; Acento = '#7AC70A'; AcentoTexto = '#000000'
       LogoOscuro = '#E6E6E6'; LogoVerde = '#1DB10C'; LogoLima = '#7AC70A'
       Capa = '#14FFFFFF'; CapaFuerte = '#24FFFFFF'; Barra = '#6E6E6E'; Cerrar = '#C42B1C'
       OkBg = '#233A22'; OkFg = '#6CCB5F'; ErrBg = '#44282A'; ErrFg = '#FF99A4'; AvBg = '#3D3214'; AvFg = '#FCE100'
       InfBg = '#1D3447'; InfFg = '#4CC2FF'; NeuBg = '#383838'; NeuFg = '#C8C8C8'
       UsbBg = '#352A4A'; UsbFg = '#C9A8F7'; WsdBg = '#1C3B38'; WsdFg = '#6FD6CC' }
} else {
    @{ Bg = '#F3F3F3'; Lateral = '#EAEAEA'; Sup = '#FFFFFF'; SupHover = '#F8F8F8'; Borde = '#E0E0E0'
       Texto = '#1A1A1A'; Tenue = '#5F5F5F'; Acento = '#138A0B'; AcentoTexto = '#FFFFFF'
       LogoOscuro = '#222222'; LogoVerde = '#19A10A'; LogoLima = '#7AC70A'
       Capa = '#0C000000'; CapaFuerte = '#18000000'; Barra = '#9A9A9A'; Cerrar = '#C42B1C'
       OkBg = '#DFF6DD'; OkFg = '#0E700E'; ErrBg = '#FDE7E9'; ErrFg = '#C42B1C'; AvBg = '#FFF4CE'; AvFg = '#8A5300'
       InfBg = '#E5F0FA'; InfFg = '#005FB8'; NeuBg = '#EBEBEB'; NeuFg = '#5C5C5C'
       UsbBg = '#F0E8FB'; UsbFg = '#6B3FA0'; WsdBg = '#DDF3F1'; WsdFg = '#0B6A63' }
}

$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Respaldo de impresoras" Width="1120" Height="780" MinWidth="920" MinHeight="620"
        WindowStartupLocation="CenterScreen" WindowStyle="None" ResizeMode="CanResize"
        Background="{{Bg}}" Foreground="{{Texto}}" FontFamily="Segoe UI Variable Text, Segoe UI" FontSize="13"
        UseLayoutRounding="True" SnapsToDevicePixels="True">
  <WindowChrome.WindowChrome>
    <WindowChrome CaptionHeight="44" ResizeBorderThickness="6" GlassFrameThickness="0" CornerRadius="0" UseAeroCaptionButtons="False"/>
  </WindowChrome.WindowChrome>
  <Window.Resources>
    <!--PALETA-->
    <FontFamily x:Key="Iconos">Segoe Fluent Icons, Segoe MDL2 Assets</FontFamily>

    <!-- Botón base: el hover se pinta con una capa encima, sirve para cualquier color de fondo -->
    <Style x:Key="Btn" TargetType="Button">
      <Setter Property="Foreground" Value="{StaticResource Texto}"/>
      <Setter Property="Background" Value="{StaticResource Sup}"/>
      <Setter Property="BorderBrush" Value="{StaticResource Borde}"/>
      <Setter Property="BorderThickness" Value="1"/>
      <Setter Property="Padding" Value="14,7"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Grid x:Name="raiz">
              <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="6"/>
              <Border x:Name="capa" CornerRadius="6" Background="Transparent"/>
              <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Grid>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="capa" Property="Background" Value="{StaticResource Capa}"/></Trigger>
              <Trigger Property="IsPressed" Value="True"><Setter TargetName="capa" Property="Background" Value="{StaticResource CapaFuerte}"/></Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="raiz" Property="Opacity" Value="0.45"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key="BtnPrimario" TargetType="Button" BasedOn="{StaticResource Btn}">
      <Setter Property="Background" Value="{StaticResource Acento}"/>
      <Setter Property="BorderBrush" Value="{StaticResource Acento}"/>
      <Setter Property="Foreground" Value="{StaticResource AcentoTexto}"/>
      <Setter Property="FontWeight" Value="SemiBold"/>
      <Setter Property="Padding" Value="20,9"/>
    </Style>
    <Style x:Key="BtnPlano" TargetType="Button" BasedOn="{StaticResource Btn}">
      <Setter Property="Background" Value="Transparent"/>
      <Setter Property="BorderThickness" Value="0"/>
      <Setter Property="Padding" Value="10,6"/>
    </Style>
    <Style x:Key="BtnVentana" TargetType="Button">
      <Setter Property="Width" Value="46"/>
      <Setter Property="Height" Value="44"/>
      <Setter Property="Foreground" Value="{StaticResource Texto}"/>
      <Setter Property="FontFamily" Value="{StaticResource Iconos}"/>
      <Setter Property="FontSize" Value="10"/>
      <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
      <Setter Property="WindowChrome.IsHitTestVisibleInChrome" Value="True"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="b" Background="Transparent"><ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/></Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="{StaticResource Capa}"/></Trigger>
              <Trigger Property="IsPressed" Value="True"><Setter TargetName="b" Property="Background" Value="{StaticResource CapaFuerte}"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key="BtnCerrar" TargetType="Button" BasedOn="{StaticResource BtnVentana}">
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="b" Background="Transparent"><ContentPresenter x:Name="c" HorizontalAlignment="Center" VerticalAlignment="Center"/></Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="b" Property="Background" Value="{StaticResource Cerrar}"/>
                <Setter Property="Foreground" Value="White"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <!-- Navegación lateral -->
    <Style x:Key="Nav" TargetType="RadioButton">
      <Setter Property="Foreground" Value="{StaticResource Texto}"/>
      <Setter Property="Height" Value="40"/>
      <Setter Property="Margin" Value="10,2"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="RadioButton">
            <Grid>
              <Border x:Name="b" CornerRadius="6" Background="Transparent"/>
              <Border x:Name="ind" Width="3" Height="18" CornerRadius="2" Background="{StaticResource Acento}" HorizontalAlignment="Left" Visibility="Collapsed"/>
              <ContentPresenter Margin="16,0,8,0" VerticalAlignment="Center"/>
            </Grid>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="{StaticResource Capa}"/></Trigger>
              <Trigger Property="IsChecked" Value="True">
                <Setter TargetName="b" Property="Background" Value="{StaticResource CapaFuerte}"/>
                <Setter TargetName="ind" Property="Visibility" Value="Visible"/>
                <Setter Property="FontWeight" Value="SemiBold"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <!-- Interruptor -->
    <Style x:Key="Interruptor" TargetType="CheckBox">
      <Setter Property="Foreground" Value="{StaticResource Texto}"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="CheckBox">
            <StackPanel x:Name="raiz" Orientation="Horizontal" Background="Transparent">
              <Border x:Name="pista" Width="40" Height="20" CornerRadius="10" BorderThickness="1" BorderBrush="{StaticResource Tenue}" Background="Transparent" VerticalAlignment="Center">
                <Ellipse x:Name="bola" Width="12" Height="12" Fill="{StaticResource Tenue}" HorizontalAlignment="Left" Margin="4,0,0,0"/>
              </Border>
              <ContentPresenter Margin="10,0,0,0" VerticalAlignment="Center"/>
            </StackPanel>
            <ControlTemplate.Triggers>
              <Trigger Property="IsChecked" Value="True">
                <Setter TargetName="pista" Property="Background" Value="{StaticResource Acento}"/>
                <Setter TargetName="pista" Property="BorderBrush" Value="{StaticResource Acento}"/>
                <Setter TargetName="bola" Property="Fill" Value="{StaticResource AcentoTexto}"/>
                <Setter TargetName="bola" Property="HorizontalAlignment" Value="Right"/>
                <Setter TargetName="bola" Property="Margin" Value="0,0,4,0"/>
              </Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="raiz" Property="Opacity" Value="0.45"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <!-- Fila de impresora: toda la tarjeta es la casilla -->
    <Style x:Key="FilaChk" TargetType="CheckBox">
      <Setter Property="Foreground" Value="{StaticResource Texto}"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
      <Setter Property="Margin" Value="0,0,0,6"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="CheckBox">
            <Border x:Name="fila" Background="{StaticResource Sup}" BorderBrush="{StaticResource Borde}" BorderThickness="1" CornerRadius="8" Padding="14,11">
              <Grid>
                <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
                <Border x:Name="caja" Width="20" Height="20" CornerRadius="4" BorderThickness="1.5" BorderBrush="{StaticResource Tenue}" Background="Transparent" VerticalAlignment="Center" Margin="0,0,14,0">
                  <TextBlock x:Name="marca" Text="&#xE73E;" FontFamily="{StaticResource Iconos}" FontSize="12" Foreground="{StaticResource AcentoTexto}" HorizontalAlignment="Center" VerticalAlignment="Center" Visibility="Collapsed"/>
                </Border>
                <ContentPresenter Grid.Column="1" VerticalAlignment="Center"/>
              </Grid>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="fila" Property="Background" Value="{StaticResource SupHover}"/></Trigger>
              <Trigger Property="IsChecked" Value="True">
                <Setter TargetName="caja" Property="Background" Value="{StaticResource Acento}"/>
                <Setter TargetName="caja" Property="BorderBrush" Value="{StaticResource Acento}"/>
                <Setter TargetName="marca" Property="Visibility" Value="Visible"/>
              </Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="fila" Property="Opacity" Value="0.7"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="Txt" TargetType="TextBox">
      <Setter Property="Foreground" Value="{StaticResource Texto}"/>
      <Setter Property="Background" Value="{StaticResource Sup}"/>
      <Setter Property="BorderBrush" Value="{StaticResource Borde}"/>
      <Setter Property="CaretBrush" Value="{StaticResource Texto}"/>
      <Setter Property="SelectionBrush" Value="{StaticResource Acento}"/>
      <Setter Property="Padding" Value="8,6"/>
      <Setter Property="VerticalContentAlignment" Value="Center"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="TextBox">
            <Border x:Name="b" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="6">
              <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="{StaticResource Tenue}"/></Trigger>
              <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="{StaticResource Acento}"/></Trigger>
              <Trigger Property="IsEnabled" Value="False"><Setter TargetName="b" Property="Opacity" Value="0.5"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <!-- Barras de desplazamiento finas -->
    <Style TargetType="ScrollBar">
      <Setter Property="Width" Value="8"/>
      <Setter Property="MinWidth" Value="8"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="ScrollBar">
            <Track x:Name="PART_Track" Orientation="Vertical" IsDirectionReversed="True">
              <Track.Thumb>
                <Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border CornerRadius="3" Background="{StaticResource Barra}" Margin="1" Opacity="0.7"/></ControlTemplate></Thumb.Template></Thumb>
              </Track.Thumb>
            </Track>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
      <Style.Triggers>
        <Trigger Property="Orientation" Value="Horizontal">
          <Setter Property="Width" Value="Auto"/>
          <Setter Property="MinWidth" Value="0"/>
          <Setter Property="Height" Value="8"/>
          <Setter Property="MinHeight" Value="8"/>
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="ScrollBar">
                <Track x:Name="PART_Track" Orientation="Horizontal">
                  <Track.Thumb>
                    <Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border CornerRadius="3" Background="{StaticResource Barra}" Margin="1" Opacity="0.7"/></ControlTemplate></Thumb.Template></Thumb>
                  </Track.Thumb>
                </Track>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Trigger>
      </Style.Triggers>
    </Style>

    <Style x:Key="Progreso" TargetType="ProgressBar">
      <Setter Property="Height" Value="3"/>
      <Setter Property="Foreground" Value="{StaticResource Acento}"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="ProgressBar">
            <Grid>
              <Border x:Name="PART_Track" Background="Transparent"/>
              <Border x:Name="PART_Indicator" Background="{TemplateBinding Foreground}" HorizontalAlignment="Left" CornerRadius="2"/>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="Pastilla" TargetType="Border">
      <Setter Property="CornerRadius" Value="11"/>
      <Setter Property="Padding" Value="10,3"/>
      <Setter Property="VerticalAlignment" Value="Center"/>
    </Style>

    <!-- Plantilla de cada impresora (filas de un DataTable) -->
    <DataTemplate x:Key="PlantillaImpresora">
      <CheckBox Style="{StaticResource FilaChk}" IsChecked="{Binding Marcada, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}">
        <Grid>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="170"/>
          </Grid.ColumnDefinitions>
          <StackPanel VerticalAlignment="Center">
            <StackPanel Orientation="Horizontal">
              <TextBlock Text="{Binding Nombre}" FontSize="14" FontWeight="SemiBold" TextTrimming="CharacterEllipsis"/>
              <TextBlock x:Name="estrella" Text="&#xE735;" FontFamily="{StaticResource Iconos}" FontSize="12" Foreground="{StaticResource AvFg}" Margin="8,0,0,0" VerticalAlignment="Center" Visibility="Collapsed" ToolTip="Predeterminada"/>
              <TextBlock x:Name="txtPred" Text="Predeterminada" FontSize="11" Foreground="{StaticResource Tenue}" Margin="4,0,0,0" VerticalAlignment="Center" Visibility="Collapsed"/>
            </StackPanel>
            <TextBlock Text="{Binding Detalle}" FontSize="12" Foreground="{StaticResource Tenue}" Margin="0,2,0,0" TextTrimming="CharacterEllipsis"/>
          </StackPanel>
          <Border x:Name="pTipo" Grid.Column="1" Style="{StaticResource Pastilla}" Margin="12,0" Background="{StaticResource NeuBg}" MinWidth="56">
            <TextBlock x:Name="tTipo" Text="{Binding TipoCorto}" FontSize="12" FontWeight="SemiBold" Foreground="{StaticResource NeuFg}" HorizontalAlignment="Center"/>
          </Border>
          <Border x:Name="pEstado" Grid.Column="2" Style="{StaticResource Pastilla}" HorizontalAlignment="Left" Background="{StaticResource NeuBg}">
            <StackPanel Orientation="Horizontal">
              <TextBlock x:Name="iEstado" Text="&#xE823;" FontFamily="{StaticResource Iconos}" FontSize="11" Foreground="{StaticResource NeuFg}" VerticalAlignment="Center" Margin="0,0,6,0"/>
              <TextBlock x:Name="tEstado" Text="{Binding Estado}" FontSize="12" Foreground="{StaticResource NeuFg}"/>
            </StackPanel>
          </Border>
        </Grid>
      </CheckBox>
      <DataTemplate.Triggers>
        <DataTrigger Binding="{Binding Pred}" Value="True">
          <Setter TargetName="estrella" Property="Visibility" Value="Visible"/>
          <Setter TargetName="txtPred" Property="Visibility" Value="Visible"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding TipoCorto}" Value="USB">
          <Setter TargetName="pTipo" Property="Background" Value="{StaticResource UsbBg}"/>
          <Setter TargetName="tTipo" Property="Foreground" Value="{StaticResource UsbFg}"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding TipoCorto}" Value="Red">
          <Setter TargetName="pTipo" Property="Background" Value="{StaticResource InfBg}"/>
          <Setter TargetName="tTipo" Property="Foreground" Value="{StaticResource InfFg}"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding TipoCorto}" Value="WSD">
          <Setter TargetName="pTipo" Property="Background" Value="{StaticResource WsdBg}"/>
          <Setter TargetName="tTipo" Property="Foreground" Value="{StaticResource WsdFg}"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding Estado}" Value="">
          <Setter TargetName="pEstado" Property="Visibility" Value="Hidden"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding EstadoTipo}" Value="ok">
          <Setter TargetName="pEstado" Property="Background" Value="{StaticResource OkBg}"/>
          <Setter TargetName="tEstado" Property="Foreground" Value="{StaticResource OkFg}"/>
          <Setter TargetName="iEstado" Property="Foreground" Value="{StaticResource OkFg}"/>
          <Setter TargetName="iEstado" Property="Text" Value="&#xE73E;"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding EstadoTipo}" Value="error">
          <Setter TargetName="pEstado" Property="Background" Value="{StaticResource ErrBg}"/>
          <Setter TargetName="tEstado" Property="Foreground" Value="{StaticResource ErrFg}"/>
          <Setter TargetName="iEstado" Property="Foreground" Value="{StaticResource ErrFg}"/>
          <Setter TargetName="iEstado" Property="Text" Value="&#xE711;"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding EstadoTipo}" Value="aviso">
          <Setter TargetName="pEstado" Property="Background" Value="{StaticResource AvBg}"/>
          <Setter TargetName="tEstado" Property="Foreground" Value="{StaticResource AvFg}"/>
          <Setter TargetName="iEstado" Property="Foreground" Value="{StaticResource AvFg}"/>
          <Setter TargetName="iEstado" Property="Text" Value="&#xE7BA;"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding EstadoTipo}" Value="pendiente">
          <Setter TargetName="pEstado" Property="Background" Value="{StaticResource AvBg}"/>
          <Setter TargetName="tEstado" Property="Foreground" Value="{StaticResource AvFg}"/>
          <Setter TargetName="iEstado" Property="Foreground" Value="{StaticResource AvFg}"/>
          <Setter TargetName="iEstado" Property="Text" Value="&#xE823;"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding EstadoTipo}" Value="proceso">
          <Setter TargetName="pEstado" Property="Background" Value="{StaticResource InfBg}"/>
          <Setter TargetName="tEstado" Property="Foreground" Value="{StaticResource InfFg}"/>
          <Setter TargetName="iEstado" Property="Foreground" Value="{StaticResource InfFg}"/>
          <Setter TargetName="iEstado" Property="Text" Value="&#xE895;"/>
        </DataTrigger>
        <DataTrigger Binding="{Binding EstadoTipo}" Value="info">
          <Setter TargetName="pEstado" Property="Background" Value="{StaticResource InfBg}"/>
          <Setter TargetName="tEstado" Property="Foreground" Value="{StaticResource InfFg}"/>
          <Setter TargetName="iEstado" Property="Foreground" Value="{StaticResource InfFg}"/>
          <Setter TargetName="iEstado" Property="Text" Value="&#xE946;"/>
        </DataTrigger>
      </DataTemplate.Triggers>
    </DataTemplate>
  </Window.Resources>

  <Border x:Name="raiz" Background="{{Bg}}" BorderBrush="{{Borde}}" BorderThickness="1">
    <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width="230"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
      <Grid.RowDefinitions><RowDefinition Height="44"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>

      <!-- Barra lateral -->
      <Border Grid.RowSpan="3" Background="{StaticResource Lateral}"/>
      <StackPanel Orientation="Horizontal" Margin="16,0,0,0" VerticalAlignment="Center">
        <Image x:Name="imgIcono" Width="18" Height="18" VerticalAlignment="Center"/>
        <TextBlock Text="Respaldo de impresoras" FontSize="12" Foreground="{StaticResource Tenue}" Margin="10,0,0,0" VerticalAlignment="Center"/>
      </StackPanel>
      <DockPanel Grid.Row="1" Grid.RowSpan="2" LastChildFill="False" Margin="0,6,0,16">
        <!-- Marca GigaTech (símbolo dibujado con los colores del tema) -->
        <StackPanel DockPanel.Dock="Top" Margin="20,4,16,22">
          <StackPanel Orientation="Horizontal">
            <Viewbox Width="38" Height="38">
              <Canvas Width="844" Height="843">
                <Rectangle Width="132" Height="131" RadiusX="16" RadiusY="16" Fill="{StaticResource LogoLima}"/>
                <Path Fill="{StaticResource LogoVerde}" Data="M197,0 H712 A131,131 0 0 1 843,131 V197 H778 V131 A66,66 0 0 0 712,66 H455 V273 H389 V66 H197 Z"/>
                <Path Fill="{StaticResource LogoOscuro}" Data="M0,197 H66 V712 A66,66 0 0 0 132,777 H389 V570 H455 V777 H646 V843 H132 A132,132 0 0 1 0,711 Z"/>
                <Rectangle Canvas.Left="148" Canvas.Top="389" Width="210" Height="66" Fill="{StaticResource LogoOscuro}"/>
                <Rectangle Canvas.Left="356" Canvas.Top="355" Width="132" Height="133" RadiusX="16" RadiusY="16" Fill="{StaticResource LogoLima}"/>
                <Path Fill="{StaticResource LogoVerde}" Data="M553,389 H843 V646 H778 V455 H553 Z"/>
                <Rectangle Canvas.Left="712" Canvas.Top="712" Width="131" Height="131" RadiusX="16" RadiusY="16" Fill="{StaticResource LogoLima}"/>
              </Canvas>
            </Viewbox>
            <TextBlock FontFamily="Segoe UI" FontWeight="Bold" FontSize="21" Margin="11,0,0,0" VerticalAlignment="Center">
              <Run Text="GIGA" Foreground="{StaticResource LogoOscuro}"/><Run Text="TECH" Foreground="{StaticResource LogoVerde}"/>
            </TextBlock>
          </StackPanel>
          <TextBlock Text="Diagnóstico claro, solución real" FontSize="11" Foreground="{StaticResource Tenue}" Margin="0,8,0,0"/>
        </StackPanel>
        <StackPanel DockPanel.Dock="Top">
          <RadioButton x:Name="navResp" Style="{StaticResource Nav}" GroupName="nav" IsChecked="True">
            <StackPanel Orientation="Horizontal">
              <TextBlock Text="&#xE74E;" FontFamily="{StaticResource Iconos}" FontSize="16" VerticalAlignment="Center"/>
              <TextBlock Text="Respaldar" Margin="14,0,0,0" FontSize="14" VerticalAlignment="Center"/>
            </StackPanel>
          </RadioButton>
          <RadioButton x:Name="navRest" Style="{StaticResource Nav}" GroupName="nav">
            <StackPanel Orientation="Horizontal">
              <TextBlock Text="&#xE777;" FontFamily="{StaticResource Iconos}" FontSize="16" VerticalAlignment="Center"/>
              <TextBlock Text="Restaurar" Margin="14,0,0,0" FontSize="14" VerticalAlignment="Center"/>
            </StackPanel>
          </RadioButton>
        </StackPanel>
        <StackPanel DockPanel.Dock="Bottom" Margin="22,0,16,0">
          <TextBlock Text="EQUIPO" FontSize="11" Foreground="{StaticResource Tenue}"/>
          <TextBlock x:Name="txtEquipo" FontSize="13" FontWeight="SemiBold" Margin="0,2,0,0" TextTrimming="CharacterEllipsis"/>
          <TextBlock x:Name="txtSistema" FontSize="11" Foreground="{StaticResource Tenue}" Margin="0,2,0,0" TextWrapping="Wrap"/>
          <Border Style="{StaticResource Pastilla}" Background="{StaticResource OkBg}" HorizontalAlignment="Left" Margin="0,10,0,0">
            <StackPanel Orientation="Horizontal">
              <TextBlock Text="&#xE83D;" FontFamily="{StaticResource Iconos}" FontSize="11" Foreground="{StaticResource OkFg}" VerticalAlignment="Center"/>
              <TextBlock Text="Administrador" FontSize="11" Foreground="{StaticResource OkFg}" Margin="6,0,0,0"/>
            </StackPanel>
          </Border>
        </StackPanel>
      </DockPanel>

      <!-- Botones de ventana -->
      <StackPanel Grid.Column="1" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Top">
        <Button x:Name="btnMin" Style="{StaticResource BtnVentana}" Content="&#xE921;"/>
        <Button x:Name="btnMax" Style="{StaticResource BtnVentana}" Content="&#xE922;"/>
        <Button x:Name="btnCerrar" Style="{StaticResource BtnCerrar}" Content="&#xE8BB;"/>
      </StackPanel>

      <!-- Contenido -->
      <Grid Grid.Row="1" Grid.Column="1" Margin="32,0,32,0">
        <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>

        <!-- Notificación -->
        <Border x:Name="snack" CornerRadius="8" Padding="14,10" Margin="0,0,0,12" Visibility="Collapsed" Background="{StaticResource OkBg}">
          <DockPanel>
            <Button x:Name="btnSnack" DockPanel.Dock="Right" Style="{StaticResource BtnPlano}" Padding="6,2" Content="&#xE711;" FontFamily="{StaticResource Iconos}" FontSize="10"/>
            <TextBlock x:Name="iSnack" Text="&#xE73E;" FontFamily="{StaticResource Iconos}" FontSize="14" VerticalAlignment="Center" Foreground="{StaticResource OkFg}"/>
            <TextBlock x:Name="tSnack" Margin="12,0,0,0" VerticalAlignment="Center" TextWrapping="Wrap" Foreground="{StaticResource OkFg}" FontWeight="SemiBold"/>
          </DockPanel>
        </Border>

        <!-- ========== Respaldar ========== -->
        <Grid x:Name="panelResp" Grid.Row="1">
          <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
          <StackPanel>
            <TextBlock Text="Respaldar impresoras" FontFamily="Segoe UI Variable Display, Segoe UI" FontSize="28" FontWeight="SemiBold"/>
            <TextBlock Text="Guarda el driver, las preferencias y el puerto de cada impresora para reinstalarlas después." Foreground="{StaticResource Tenue}" Margin="0,4,0,0"/>
          </StackPanel>
          <DockPanel Grid.Row="1" Margin="0,20,0,10">
            <StackPanel Orientation="Horizontal" DockPanel.Dock="Left">
              <Button x:Name="btnTodas" Style="{StaticResource Btn}" Content="Seleccionar todas"/>
              <Button x:Name="btnNinguna" Style="{StaticResource Btn}" Content="Ninguna" Margin="8,0,0,0"/>
              <Button x:Name="btnRefrescar" Style="{StaticResource BtnPlano}" Margin="8,0,0,0">
                <StackPanel Orientation="Horizontal">
                  <TextBlock Text="&#xE72C;" FontFamily="{StaticResource Iconos}" VerticalAlignment="Center"/>
                  <TextBlock Text="Refrescar" Margin="8,0,0,0"/>
                </StackPanel>
              </Button>
            </StackPanel>
            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center">
              <TextBlock x:Name="txtCuenta" Foreground="{StaticResource Tenue}" VerticalAlignment="Center" Margin="0,0,20,0"/>
              <CheckBox x:Name="chkVirtuales" Style="{StaticResource Interruptor}" Content="Mostrar virtuales"/>
            </StackPanel>
          </DockPanel>
          <ScrollViewer Grid.Row="2" VerticalScrollBarVisibility="Auto" Padding="0,0,4,0">
            <ItemsControl x:Name="lstResp" ItemTemplate="{StaticResource PlantillaImpresora}"/>
          </ScrollViewer>
          <Border Grid.Row="3" Background="{StaticResource Sup}" BorderBrush="{StaticResource Borde}" BorderThickness="1" CornerRadius="8" Padding="16,12" Margin="0,10,0,16">
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
              <StackPanel>
                <TextBlock Text="Carpeta destino" FontSize="12" Foreground="{StaticResource Tenue}" Margin="0,0,0,4"/>
                <TextBox x:Name="txtDest" Style="{StaticResource Txt}"/>
              </StackPanel>
              <Button x:Name="btnExaminar" Grid.Column="1" Style="{StaticResource Btn}" Margin="10,0,0,0" VerticalAlignment="Bottom">
                <StackPanel Orientation="Horizontal">
                  <TextBlock Text="&#xE8DA;" FontFamily="{StaticResource Iconos}" VerticalAlignment="Center"/>
                  <TextBlock Text="Examinar" Margin="8,0,0,0"/>
                </StackPanel>
              </Button>
              <Button x:Name="btnRespaldar" Grid.Column="2" Style="{StaticResource BtnPrimario}" Margin="16,0,0,0" VerticalAlignment="Bottom" Content="Respaldar seleccionadas"/>
            </Grid>
          </Border>
        </Grid>

        <!-- ========== Restaurar ========== -->
        <Grid x:Name="panelRest" Grid.Row="1" Visibility="Collapsed">
          <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/>
          </Grid.RowDefinitions>
          <StackPanel>
            <TextBlock Text="Restaurar impresoras" FontFamily="Segoe UI Variable Display, Segoe UI" FontSize="28" FontWeight="SemiBold"/>
            <TextBlock Text="Instala los drivers del backup y recrea cada impresora con su nombre y preferencias." Foreground="{StaticResource Tenue}" Margin="0,4,0,0"/>
          </StackPanel>
          <Border Grid.Row="1" Background="{StaticResource Sup}" BorderBrush="{StaticResource Borde}" BorderThickness="1" CornerRadius="8" Padding="16,12" Margin="0,20,0,0">
            <DockPanel>
              <Button x:Name="btnAbrir" DockPanel.Dock="Right" Style="{StaticResource Btn}" VerticalAlignment="Center">
                <StackPanel Orientation="Horizontal">
                  <TextBlock Text="&#xE8DA;" FontFamily="{StaticResource Iconos}" VerticalAlignment="Center"/>
                  <TextBlock Text="Abrir backup" Margin="8,0,0,0"/>
                </StackPanel>
              </Button>
              <TextBlock Text="&#xE8B7;" FontFamily="{StaticResource Iconos}" FontSize="22" Foreground="{StaticResource Acento}" VerticalAlignment="Center"/>
              <StackPanel Margin="14,0,12,0" VerticalAlignment="Center">
                <TextBlock x:Name="txtInfoBackup" Text="Ningún backup abierto" FontWeight="SemiBold"/>
                <TextBlock x:Name="txtOrigen" Text="Abre la carpeta que contiene manifest.json" FontSize="12" Foreground="{StaticResource Tenue}" TextTrimming="CharacterEllipsis" Margin="0,2,0,0"/>
              </StackPanel>
            </DockPanel>
          </Border>
          <Border x:Name="bannerPend" Grid.Row="2" Background="{StaticResource InfBg}" CornerRadius="8" Padding="14,10" Margin="0,10,0,0" Visibility="Collapsed">
            <DockPanel>
              <Button x:Name="btnCancelarPend" DockPanel.Dock="Right" Style="{StaticResource BtnPlano}" Foreground="{StaticResource InfFg}" Content="Cancelar pendientes"/>
              <TextBlock Text="&#xE823;" FontFamily="{StaticResource Iconos}" FontSize="14" Foreground="{StaticResource InfFg}" VerticalAlignment="Center"/>
              <TextBlock x:Name="txtPend" Margin="12,0,0,0" Foreground="{StaticResource InfFg}" VerticalAlignment="Center" TextWrapping="Wrap"/>
            </DockPanel>
          </Border>
          <DockPanel Grid.Row="3" Margin="0,16,0,10">
            <StackPanel Orientation="Horizontal" DockPanel.Dock="Left">
              <Button x:Name="btnTodasR" Style="{StaticResource Btn}" Content="Seleccionar todas"/>
              <Button x:Name="btnNingunaR" Style="{StaticResource Btn}" Content="Ninguna" Margin="8,0,0,0"/>
            </StackPanel>
            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center">
              <CheckBox x:Name="chkPred" Style="{StaticResource Interruptor}" IsChecked="True" Content="Establecer predeterminada"/>
              <TextBlock Text="Esperar USB" Foreground="{StaticResource Tenue}" VerticalAlignment="Center" Margin="24,0,8,0"/>
              <TextBox x:Name="txtEspera" Style="{StaticResource Txt}" Width="56" Text="60" HorizontalContentAlignment="Center" Padding="4,5"/>
              <TextBlock Text="s" Foreground="{StaticResource Tenue}" VerticalAlignment="Center" Margin="6,0,0,0" ToolTip="0 = no esperar: las USB quedan pendientes y se configuran solas al conectarlas"/>
            </StackPanel>
          </DockPanel>
          <Grid Grid.Row="4">
            <ScrollViewer VerticalScrollBarVisibility="Auto" Padding="0,0,4,0">
              <ItemsControl x:Name="lstRest" ItemTemplate="{StaticResource PlantillaImpresora}"/>
            </ScrollViewer>
            <StackPanel x:Name="vacioRest" HorizontalAlignment="Center" VerticalAlignment="Center">
              <TextBlock Text="&#xE749;" FontFamily="{StaticResource Iconos}" FontSize="40" Foreground="{StaticResource Tenue}" HorizontalAlignment="Center" Opacity="0.6"/>
              <TextBlock Text="Abre un backup para ver sus impresoras" Foreground="{StaticResource Tenue}" Margin="0,12,0,0"/>
            </StackPanel>
          </Grid>
          <Border x:Name="bannerAviso" Grid.Row="5" Background="{StaticResource AvBg}" CornerRadius="8" Padding="16,12" Margin="0,10,0,0" Visibility="Collapsed">
            <DockPanel>
              <Button x:Name="btnPendiente" DockPanel.Dock="Right" Style="{StaticResource Btn}" Content="Dejar pendiente"/>
              <TextBlock Text="&#xE88E;" FontFamily="{StaticResource Iconos}" FontSize="20" Foreground="{StaticResource AvFg}" VerticalAlignment="Center"/>
              <StackPanel Margin="14,0,12,0" VerticalAlignment="Center">
                <TextBlock x:Name="txtAviso" FontSize="15" FontWeight="SemiBold" Foreground="{StaticResource AvFg}" TextWrapping="Wrap"/>
                <TextBlock Text="Si no la tiene a mano, pulse 'Dejar pendiente': se configurará sola al conectarla." FontSize="12" Foreground="{StaticResource AvFg}" Opacity="0.85" Margin="0,2,0,0"/>
              </StackPanel>
            </DockPanel>
          </Border>
          <DockPanel Grid.Row="6" Margin="0,10,0,16" LastChildFill="False">
            <Button x:Name="btnRestaurar" DockPanel.Dock="Right" Style="{StaticResource BtnPrimario}" Content="Restaurar seleccionadas"/>
            <Button x:Name="btnPrueba" DockPanel.Dock="Right" Style="{StaticResource Btn}" Margin="0,0,10,0">
              <StackPanel Orientation="Horizontal">
                <TextBlock Text="&#xE749;" FontFamily="{StaticResource Iconos}" VerticalAlignment="Center"/>
                <TextBlock Text="Página de prueba" Margin="8,0,0,0"/>
              </StackPanel>
            </Button>
            <TextBlock x:Name="txtCuentaR" DockPanel.Dock="Left" Foreground="{StaticResource Tenue}" VerticalAlignment="Center"/>
          </DockPanel>
        </Grid>
      </Grid>

      <!-- Progreso y registro -->
      <Border Grid.Row="2" Grid.Column="1" BorderBrush="{StaticResource Borde}" BorderThickness="0,1,0,0">
        <StackPanel>
          <ProgressBar x:Name="barra" Style="{StaticResource Progreso}" Minimum="0" Maximum="1" Value="0"/>
          <DockPanel Margin="32,8,24,8">
            <Button x:Name="btnRegistro" DockPanel.Dock="Right" Style="{StaticResource BtnPlano}" Padding="8,4">
              <StackPanel Orientation="Horizontal">
                <TextBlock Text="Registro" FontSize="12"/>
                <TextBlock x:Name="iRegistro" Text="&#xE70E;" FontFamily="{StaticResource Iconos}" FontSize="10" Margin="8,0,0,0" VerticalAlignment="Center"/>
              </StackPanel>
            </Button>
            <TextBlock x:Name="txtUltimo" FontSize="12" Foreground="{StaticResource Tenue}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
          </DockPanel>
          <TextBox x:Name="txtLog" Style="{StaticResource Txt}" Height="150" Margin="32,0,32,16" IsReadOnly="True" FontFamily="Cascadia Mono, Consolas" FontSize="12" Visibility="Collapsed"
                   VerticalContentAlignment="Top" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Auto" TextWrapping="NoWrap"/>
        </StackPanel>
      </Border>
    </Grid>
  </Border>
</Window>
'@

# Inserta la paleta como recursos y en los atributos de la ventana
$recursos = ($paleta.Keys | ForEach-Object { '<SolidColorBrush x:Key="{0}" Color="{1}"/>' -f $_, $paleta[$_] }) -join "`n    "
$xaml = $xaml.Replace('<!--PALETA-->', $recursos)
foreach ($k in $paleta.Keys) { $xaml = $xaml.Replace("{{$k}}", $paleta[$k]) }

$win = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader ([xml]$xaml)))
$ui = @{}
foreach ($n in 'raiz', 'imgIcono', 'navResp', 'navRest', 'txtEquipo', 'txtSistema', 'btnMin', 'btnMax', 'btnCerrar', 'snack', 'btnSnack', 'iSnack', 'tSnack',
    'panelResp', 'btnTodas', 'btnNinguna', 'btnRefrescar', 'txtCuenta', 'chkVirtuales', 'lstResp', 'txtDest', 'btnExaminar', 'btnRespaldar',
    'panelRest', 'btnAbrir', 'txtInfoBackup', 'txtOrigen', 'bannerPend', 'btnCancelarPend', 'txtPend', 'btnTodasR', 'btnNingunaR', 'chkPred',
    'txtEspera', 'lstRest', 'vacioRest', 'bannerAviso', 'btnPendiente', 'txtAviso', 'btnRestaurar', 'btnPrueba', 'txtCuentaR',
    'barra', 'btnRegistro', 'iRegistro', 'txtUltimo', 'txtLog') {
    $ui[$n] = $win.FindName($n)
}
$win.Title = "GigaTech · Respaldo de impresoras - $env:COMPUTERNAME"
try {
    $decIcono = New-Object Windows.Media.Imaging.IconBitmapDecoder((New-Object IO.MemoryStream(, [Convert]::FromBase64String($IconoBase64))), 'PreservePixelFormat', 'OnLoad')
    $win.Icon = $decIcono.Frames[0]
    $ui.imgIcono.Source = $decIcono.Frames | Where-Object { $_.PixelWidth -eq 64 } | Select-Object -First 1
} catch {}
$ui.txtEquipo.Text = $env:COMPUTERNAME
try { $ui.txtSistema.Text = (Get-CimInstance Win32_OperatingSystem).Caption -replace '^Microsoft ', '' } catch {}

$script:Tarea = $null
$script:CarpetaBackup = $null

# ================= Datos de las listas (DataTable: avisa sola a la interfaz de cada cambio) =================
function Nueva-Tabla {
    $t = New-Object Data.DataTable
    foreach ($c in 'Nombre', 'TipoCorto', 'Detalle', 'Estado', 'EstadoTipo') { $t.Columns.Add($c, [string]).DefaultValue = '' }
    foreach ($c in 'Marcada', 'Pred', 'Virtual') { $t.Columns.Add($c, [bool]).DefaultValue = $false }
    $t.PrimaryKey = @($t.Columns['Nombre'])
    , $t   # la coma evita que PowerShell enumere la tabla al devolverla
}
$tablaResp = Nueva-Tabla
$tablaRest = Nueva-Tabla
$ui.lstResp.ItemsSource = $tablaResp.DefaultView
$ui.lstRest.ItemsSource = $tablaRest.DefaultView

function Tipo-Corto([string]$Tipo) {
    switch ($Tipo) { 'Red TCP/IP' { 'Red' } 'USB' { 'USB' } 'WSD' { 'WSD' } default { 'Otro' } }
}

function Filas-Visibles($Tabla) { @($Tabla.DefaultView | ForEach-Object { $_.Row }) }

function Actualizar-Cuentas {
    $n = @(Filas-Visibles $tablaResp | Where-Object { $_['Marcada'] }).Count
    $ui.txtCuenta.Text = "$n de $($tablaResp.DefaultView.Count) seleccionadas"
    $m = @($tablaRest.Rows | Where-Object { $_['Marcada'] }).Count
    $ui.txtCuentaR.Text = if ($tablaRest.Rows.Count) { "$m de $($tablaRest.Rows.Count) seleccionadas" } else { '' }
}
$tablaResp.add_ColumnChanged({ if ($_.Column.ColumnName -eq 'Marcada') { Actualizar-Cuentas } })
$tablaRest.add_ColumnChanged({ if ($_.Column.ColumnName -eq 'Marcada') { Actualizar-Cuentas } })

# ================= Funciones de la interfaz =================
function Agregar-LogUI([string]$Texto) {
    $ui.txtLog.AppendText($Texto + "`r`n")
    $ui.txtLog.ScrollToEnd()
    $ui.txtUltimo.Text = $Texto
}

# Notificación dentro de la ventana (ok, error, aviso, info)
$timerSnack = New-Object Windows.Threading.DispatcherTimer
$timerSnack.Interval = [TimeSpan]::FromSeconds(12)
$timerSnack.Add_Tick({ $ui.snack.Visibility = 'Collapsed'; $timerSnack.Stop() })
function Mostrar-Notificacion([string]$Texto, [string]$Tipo = 'ok') {
    $map = @{ ok = @('OkBg', 'OkFg', [char]0xE73E); error = @('ErrBg', 'ErrFg', [char]0xE783); aviso = @('AvBg', 'AvFg', [char]0xE7BA); info = @('InfBg', 'InfFg', [char]0xE946) }
    $c = $map[$Tipo]
    $ui.snack.Background = $win.Resources[$c[0]]
    $ui.tSnack.Foreground = $win.Resources[$c[1]]
    $ui.iSnack.Foreground = $win.Resources[$c[1]]
    $ui.iSnack.Text = [string]$c[2]
    $ui.tSnack.Text = $Texto
    $ui.snack.Visibility = 'Visible'
    $timerSnack.Stop(); $timerSnack.Start()
}

function Llenar-TablaRespaldo {
    $marcadas = @{}
    foreach ($r in $tablaResp.Rows) { if ($r['Marcada']) { $marcadas[$r['Nombre']] = $true } }
    $tablaResp.Rows.Clear()
    foreach ($imp in $script:Impresoras) {
        $r = $tablaResp.NewRow()
        $r['Nombre'] = $imp.Nombre
        $r['TipoCorto'] = Tipo-Corto $imp.Tipo
        $puerto = if ($imp.Tipo -eq 'Red TCP/IP') { $imp.Puerto.Host } else { $imp.Puerto.Nombre }
        $r['Detalle'] = "$($imp.Driver)  ·  $puerto"
        $r['Pred'] = $imp.Predeterminada
        $r['Virtual'] = $imp.Virtual
        $r['Marcada'] = [bool]$marcadas[$imp.Nombre]
        $tablaResp.Rows.Add($r)
    }
    Aplicar-FiltroVirtuales
}

function Aplicar-FiltroVirtuales {
    $tablaResp.DefaultView.RowFilter = if ($ui.chkVirtuales.IsChecked) { '' } else { 'Virtual = false' }
    Actualizar-Cuentas
}

function Refrescar-Impresoras {
    $win.Cursor = [Windows.Input.Cursors]::Wait
    try {
        $script:Impresoras = @(Obtener-Impresoras | Sort-Object Nombre)
        Llenar-TablaRespaldo
        $virt = @($script:Impresoras | Where-Object Virtual).Count
        Escribir-Log "Impresoras instaladas: $($script:Impresoras.Count) ($virt virtuales u ocultas)."
    } catch {
        Escribir-Log "Error leyendo impresoras: $($_.Exception.Message)" 'ERROR'
    } finally {
        $win.Cursor = $null
    }
}

function Cargar-Backup([string]$Carpeta) {
    try {
        $m = Leer-Manifest $Carpeta
        if (-not $m -or -not @($m.Impresoras | Where-Object { $_.Nombre }).Count) { throw 'sin impresoras' }
    } catch {
        Mostrar-Notificacion "No se pudo leer un backup válido (manifest.json) en $Carpeta" 'error'
        return
    }
    $script:CarpetaBackup = $Carpeta
    $ui.txtInfoBackup.Text = "Backup de $($m.Equipo)  ·  $($m.Fecha)"
    $ui.txtOrigen.Text = $Carpeta
    $tablaRest.Rows.Clear()
    $pred = ''
    foreach ($e in @($m.Impresoras)) {
        $r = $tablaRest.NewRow()
        $r['Nombre'] = $e.Nombre
        $r['TipoCorto'] = Tipo-Corto $e.Tipo
        $puerto = if ($e.Tipo -eq 'Red TCP/IP') { "$($e.Puerto.Host):$($e.Puerto.Numero)" } else { $e.Puerto.Nombre }
        $r['Detalle'] = "$($e.Driver.Nombre)  ·  $puerto"
        $r['Pred'] = [bool]$e.Predeterminada
        if (@($e.Errores).Count) {
            $r['Estado'] = 'Error en el respaldo'; $r['EstadoTipo'] = 'error'
        } else {
            $r['Estado'] = 'Pendiente'; $r['EstadoTipo'] = 'neutro'; $r['Marcada'] = $true
        }
        if ($e.Predeterminada) { $pred = $e.Nombre }
        $tablaRest.Rows.Add($r)
    }
    $ui.vacioRest.Visibility = if ($tablaRest.Rows.Count) { 'Collapsed' } else { 'Visible' }
    $ui.chkPred.IsEnabled = [bool]$pred
    $ui.chkPred.Content = if ($pred) { "Predeterminada: $pred" } else { 'Ninguna era predeterminada' }
    Actualizar-Cuentas
    Escribir-Log "Backup cargado: $Carpeta ($(@($m.Impresoras).Count) impresoras, equipo $($m.Equipo), $($m.Fecha))."
}

# Busca el backup más reciente junto al programa
function Buscar-BackupLocal {
    Get-ChildItem -LiteralPath $CarpetaPrograma -Directory -Filter 'Backup_Impresoras_*' -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'manifest.json') } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}

function Actualizar-Pendientes {
    $lista = @(Leer-Pendientes)
    if ($lista.Count) {
        $ui.txtPend.Text = "$($lista.Count) impresora(s) USB pendientes ($(($lista | ForEach-Object { $_.Nombre }) -join ', ')): se configurarán solas al conectarlas."
        $ui.bannerPend.Visibility = 'Visible'
    } else {
        $ui.bannerPend.Visibility = 'Collapsed'
    }
}

# Selector de carpeta con el diálogo moderno del Explorador
function Elegir-Carpeta([string]$Inicial, [string]$Titulo) {
    $d = New-Object Microsoft.Win32.OpenFileDialog
    $d.Title = $Titulo
    $d.ValidateNames = $false
    $d.CheckFileExists = $false
    $d.CheckPathExists = $true
    $d.FileName = 'Seleccionar esta carpeta'
    if ($Inicial -and (Test-Path -LiteralPath $Inicial)) { $d.InitialDirectory = $Inicial }
    if ($d.ShowDialog($win)) { Split-Path -Parent $d.FileName }
}

$controlesBloqueables = @('btnTodas', 'btnNinguna', 'btnRefrescar', 'chkVirtuales', 'lstResp', 'txtDest', 'btnExaminar', 'btnRespaldar',
    'btnAbrir', 'btnCancelarPend', 'btnTodasR', 'btnNingunaR', 'chkPred', 'txtEspera', 'lstRest', 'btnRestaurar', 'btnPrueba')
function Bloquear-UI([bool]$Ocupado) {
    foreach ($n in $controlesBloqueables) { $ui[$n].IsEnabled = -not $Ocupado }
}

# Ejecuta un script en un runspace aparte para no congelar la ventana
function Iniciar-Tarea([string]$Codigo, [hashtable]$Variables, [scriptblock]$AlTerminar) {
    $rs = [runspacefactory]::CreateRunspace()
    $rs.ApartmentState = 'STA'
    $rs.Open()
    $rs.SessionStateProxy.SetVariable('sync', $sync)
    foreach ($k in $Variables.Keys) { $rs.SessionStateProxy.SetVariable($k, $Variables[$k]) }
    $ps = [powershell]::Create()
    $ps.Runspace = $rs
    [void]$ps.AddScript($Nucleo.ToString() + "`n" + $Codigo)
    Bloquear-UI $true
    $ui.barra.Value = 0
    $script:Tarea = @{ PS = $ps; Handle = $ps.BeginInvoke(); AlTerminar = $AlTerminar }
}

function Terminar-Tarea {
    $t = $script:Tarea
    $script:Tarea = $null
    try { [void]$t.PS.EndInvoke($t.Handle) } catch { Escribir-Log "Error en la tarea: $($_.Exception.Message)" 'ERROR' }
    foreach ($e in $t.PS.Streams.Error) { Escribir-Log "Error: $e" 'ERROR' }
    $t.PS.Runspace.Dispose()
    $t.PS.Dispose()
    Bloquear-UI $false
    if ($t.AlTerminar) { & $t.AlTerminar }
}

# Resumen de estados de una tabla: @{ok=..; error=..; pendiente=..}
function Contar-Estados($Tabla) {
    $c = @{ ok = 0; error = 0; pendiente = 0; aviso = 0 }
    foreach ($r in $Tabla.Rows) { if ($c.ContainsKey($r['EstadoTipo'])) { $c[$r['EstadoTipo']]++ } }
    $c
}

# Temporizador: vacía la cola de mensajes del runspace y detecta el fin de la tarea
$timer = New-Object Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(150)
$timer.Add_Tick({
    $msg = $null
    while ($sync.Cola.TryDequeue([ref]$msg)) {
        switch ($msg.T) {
            'log' {
                Agregar-LogUI $msg.Texto
                if ($msg.Nivel -eq 'ERROR') { Mostrar-Registro $true }
            }
            'prog' {
                $ui.barra.Maximum = [Math]::Max(1, $msg.Maximo)
                $ui.barra.Value = [Math]::Min($ui.barra.Maximum, $msg.Valor)
            }
            'estado' {
                # (asignación directa: un 'if' que devuelve la tabla la enumeraría)
                $tabla = $tablaRest
                if ($msg.Lista -eq 'R') { $tabla = $tablaResp }
                $r = $tabla.Rows.Find($msg.Nombre)
                if ($r) { $r['Estado'] = $msg.Estado; $r['EstadoTipo'] = $msg.Tipo }
            }
            'aviso' {
                $ui.txtAviso.Text = $msg.Texto
                $ui.bannerAviso.Visibility = if ($msg.Texto) { 'Visible' } else { 'Collapsed' }
                if ($msg.Texto) { $ui.navRest.IsChecked = $true; [void]$win.Activate() }
            }
        }
    }
    if ($script:Tarea -and $script:Tarea.Handle.IsCompleted) { Terminar-Tarea }
})

# ================= Eventos =================
# Ventana
$ui.btnMin.Add_Click({ $win.WindowState = 'Minimized' })
$ui.btnMax.Add_Click({ $win.WindowState = if ($win.WindowState -eq 'Maximized') { 'Normal' } else { 'Maximized' } })
$ui.btnCerrar.Add_Click({ $win.Close() })
$win.Add_StateChanged({
    # Al maximizar sin marco, Windows recorta el borde: se compensa con un margen
    if ($win.WindowState -eq 'Maximized') { $ui.raiz.Margin = New-Object Windows.Thickness 7; $ui.btnMax.Content = [string][char]0xE923 }
    else { $ui.raiz.Margin = New-Object Windows.Thickness 0; $ui.btnMax.Content = [string][char]0xE922 }
})
$ui.btnSnack.Add_Click({ $ui.snack.Visibility = 'Collapsed' })
function Mostrar-Registro([bool]$Visible) {
    $ui.txtLog.Visibility = if ($Visible) { 'Visible' } else { 'Collapsed' }
    $ui.iRegistro.Text = if ($Visible) { [string][char]0xE70D } else { [string][char]0xE70E }
    if ($Visible) { $ui.txtLog.ScrollToEnd() }
}
$ui.btnRegistro.Add_Click({ Mostrar-Registro ($ui.txtLog.Visibility -ne 'Visible') })
$ui.navResp.Add_Checked({ $ui.panelResp.Visibility = 'Visible'; $ui.panelRest.Visibility = 'Collapsed' })
$ui.navRest.Add_Checked({ $ui.panelResp.Visibility = 'Collapsed'; $ui.panelRest.Visibility = 'Visible' })

# Respaldar
$ui.btnTodas.Add_Click({ foreach ($r in Filas-Visibles $tablaResp) { $r['Marcada'] = $true } })
$ui.btnNinguna.Add_Click({ foreach ($r in $tablaResp.Rows) { $r['Marcada'] = $false } })
$ui.btnRefrescar.Add_Click({ Refrescar-Impresoras })
$ui.chkVirtuales.Add_Click({ Aplicar-FiltroVirtuales })

$ui.btnExaminar.Add_Click({
    $padre = Split-Path -Parent $ui.txtDest.Text
    $c = Elegir-Carpeta $padre 'Elija dónde crear la carpeta del respaldo'
    if ($c) { $ui.txtDest.Text = Join-Path $c ("Backup_Impresoras_{0}_{1:yyyy-MM-dd}" -f $env:COMPUTERNAME, (Get-Date)) }
})

$ui.btnRespaldar.Add_Click({
    $nombres = @(Filas-Visibles $tablaResp | Where-Object { $_['Marcada'] } | ForEach-Object { $_['Nombre'] })
    if (-not $nombres.Count) { Mostrar-Notificacion 'Marque al menos una impresora.' 'aviso'; return }
    $destino = $ui.txtDest.Text.Trim()
    if (-not $destino) { return }
    if (Test-Path -LiteralPath (Join-Path $destino 'manifest.json')) {
        $r = [Windows.MessageBox]::Show($win, "La carpeta ya contiene un respaldo:`n$destino`n`n¿Sobrescribirlo?", 'Respaldar', 'YesNo', 'Question')
        if ($r -ne 'Yes') { return }
    }
    try {
        New-Item -ItemType Directory -Force -Path $destino | Out-Null
    } catch {
        Mostrar-Notificacion "No se pudo crear la carpeta: $($_.Exception.Message)" 'error'
        return
    }
    foreach ($r in $tablaResp.Rows) {
        if ($r['Marcada']) { $r['Estado'] = 'En cola'; $r['EstadoTipo'] = 'neutro' } else { $r['Estado'] = '' }
    }
    $ui.snack.Visibility = 'Collapsed'
    $sync.ArchivoLog = Join-Path $destino ("respaldo_{0:yyyyMMdd_HHmmss}.log" -f (Get-Date))
    Escribir-Log "Respaldando $($nombres.Count) impresora(s) en $destino"
    Iniciar-Tarea 'Respaldar-Impresoras -Nombres $Nombres -Destino $Destino' @{ Nombres = $nombres; Destino = $destino } {
        $sync.ArchivoLog = $null
        $c = Contar-Estados $tablaResp
        Cargar-Backup $ui.txtDest.Text.Trim()
        if ($c.error) { Mostrar-Notificacion "Respaldo terminado con errores: $($c.ok + $c.aviso) correctas, $($c.error) con error. Revise el registro." 'error' }
        else { Mostrar-Notificacion "Respaldo terminado: $($c.ok + $c.aviso) impresora(s) guardadas en $($ui.txtDest.Text.Trim())" 'ok' }
    }
})

# Restaurar
$ui.btnTodasR.Add_Click({ foreach ($r in $tablaRest.Rows) { $r['Marcada'] = $true } })
$ui.btnNingunaR.Add_Click({ foreach ($r in $tablaRest.Rows) { $r['Marcada'] = $false } })
$ui.btnPendiente.Add_Click({ $sync.Saltar = $true })

$ui.btnAbrir.Add_Click({
    $d = New-Object Microsoft.Win32.OpenFileDialog
    $d.Title = 'Abrir backup (manifest.json)'
    $d.Filter = 'Backup de impresoras (manifest.json)|manifest.json'
    $d.InitialDirectory = if ($script:CarpetaBackup) { $script:CarpetaBackup } else { $CarpetaPrograma }
    if ($d.ShowDialog($win)) { Cargar-Backup (Split-Path -Parent $d.FileName) }
})

$ui.btnCancelarPend.Add_Click({
    $r = [Windows.MessageBox]::Show($win, 'Se eliminará la tarea programada y las impresoras USB pendientes no se configurarán solas. ¿Continuar?', 'Cancelar pendientes', 'YesNo', 'Question')
    if ($r -ne 'Yes') { return }
    Quitar-Pendientes
    Actualizar-Pendientes
    Escribir-Log 'Pendientes cancelados y tarea eliminada.'
})

$ui.btnRestaurar.Add_Click({
    if (-not $script:CarpetaBackup) { Mostrar-Notificacion 'Primero abra la carpeta de un backup.' 'aviso'; return }
    $nombres = @($tablaRest.Rows | Where-Object { $_['Marcada'] } | ForEach-Object { $_['Nombre'] })
    if (-not $nombres.Count) { Mostrar-Notificacion 'Marque al menos una impresora.' 'aviso'; return }
    $espera = 0
    if (-not [int]::TryParse($ui.txtEspera.Text.Trim(), [ref]$espera) -or $espera -lt 0) { Mostrar-Notificacion 'La espera USB debe ser un número de segundos (0 = no esperar).' 'aviso'; return }
    foreach ($r in $tablaRest.Rows) {
        if ($r['Marcada']) { $r['Estado'] = 'En cola'; $r['EstadoTipo'] = 'neutro' }
    }
    $ui.snack.Visibility = 'Collapsed'
    # Log junto al backup; si el USB está protegido contra escritura, en TEMP
    $sync.ArchivoLog = Join-Path $script:CarpetaBackup ("restauracion_{0:yyyyMMdd_HHmmss}.log" -f (Get-Date))
    try { [IO.File]::AppendAllText($sync.ArchivoLog, '') } catch { $sync.ArchivoLog = Join-Path $env:TEMP (Split-Path -Leaf $sync.ArchivoLog) }
    Escribir-Log "Restaurando $($nombres.Count) impresora(s) desde $($script:CarpetaBackup)"
    $vars = @{ Carpeta = $script:CarpetaBackup; Nombres = $nombres; Espera = $espera; Pred = [bool]($ui.chkPred.IsEnabled -and $ui.chkPred.IsChecked); Programa = $RutaPrograma }
    Iniciar-Tarea 'Restaurar-Impresoras -Carpeta $Carpeta -Nombres $Nombres -TimeoutUsb $Espera -Predeterminada $Pred -Programa $Programa' $vars {
        $sync.ArchivoLog = $null
        $ui.bannerAviso.Visibility = 'Collapsed'
        Refrescar-Impresoras
        Actualizar-Pendientes
        $c = Contar-Estados $tablaRest
        $texto = "Restauración terminada: $($c.ok) lista(s)"
        if ($c.pendiente) { $texto += ", $($c.pendiente) pendiente(s) de conectar (se configurarán solas)" }
        if ($c.error) { $texto += ", $($c.error) con error. Revise el registro." }
        Mostrar-Notificacion $texto $(if ($c.error) { 'error' } elseif ($c.pendiente) { 'info' } else { 'ok' })
    }
})

$ui.btnPrueba.Add_Click({
    $nombres = @($tablaRest.Rows | Where-Object { $_['Marcada'] } | ForEach-Object { $_['Nombre'] })
    if (-not $nombres.Count) { Mostrar-Notificacion 'Marque las impresoras a probar.' 'aviso'; return }
    foreach ($n in $nombres) {
        $filtro = "Name='{0}'" -f ($n -replace '\\', '\\' -replace "'", "\'")
        $imp = Get-CimInstance Win32_Printer -Filter $filtro -ErrorAction SilentlyContinue
        if (-not $imp) { Escribir-Log "'$n' no está instalada; no se envía página de prueba." 'AVISO'; continue }
        $r = Invoke-CimMethod -InputObject $imp -MethodName PrintTestPage
        if ($r.ReturnValue -eq 0) { Escribir-Log "Página de prueba enviada a '$n'." }
        else { Escribir-Log "No se pudo enviar la página de prueba a '$n' (código $($r.ReturnValue))." 'ERROR' }
    }
})

$win.Add_ContentRendered({
    Escribir-Log "Equipo: $env:COMPUTERNAME - carpeta del programa: $CarpetaPrograma"
    $ui.txtDest.Text = Join-Path $CarpetaPrograma ("Backup_Impresoras_{0}_{1:yyyy-MM-dd}" -f $env:COMPUTERNAME, (Get-Date))
    Refrescar-Impresoras
    $b = Buscar-BackupLocal
    if ($b) { Cargar-Backup $b }
    Actualizar-Pendientes
})
$win.Add_Closing({
    if ($script:Tarea) {
        $r = [Windows.MessageBox]::Show($win, 'Hay una tarea en curso. ¿Cerrar de todos modos?', 'Salir', 'YesNo', 'Warning')
        if ($r -ne 'Yes') { $_.Cancel = $true; return }
        try { $script:Tarea.PS.Stop() } catch {}
    }
    $timer.Stop()
})

$timer.Start()
[void]$win.ShowDialog()
#endregion
