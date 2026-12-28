# Historial de versiones · Caja de Herramientas GigaTech

La versión se define en `AppInfo.Version` (Program.cs) y se muestra arriba a la derecha de cada ventana.

## 1.35.1
- **Control de Windows Update: ya no sale «Necesitas algunas actualizaciones».** Al postergar, dejar solo drivers o bloquear, la Caja apaga también las notificaciones de Windows Update de los usuarios con sesión abierta. «Quitar la postergación» y «Reactivar todo» las vuelven a mostrar.
- **Control de Windows Update: avisa si la postergación quedó incompleta.** Pasa en equipos postergados con una Caja anterior, donde Windows seguía avisando o no respetaba la pausa. Aparece un aviso arriba y el botón **«Corregir la postergación»**, que completa lo que falta y conserva el modo y el plazo del equipo.
- Control de Windows Update: arriba se ve de un vistazo cómo está el equipo (en pausa y hasta cuándo, solo drivers, bloqueo total o sin postergación).

## 1.35.0
- **Límite de CPU: prueba larga de 3 minutos que dice qué frena al procesador.** Lo pone al 100 % con una carga pesada y muestra en vivo temperatura, velocidad y vatios. Al final da la causa más probable: calor, cargador o límite de energía, plan de Windows, o que aguanta bien. Se detiene sola antes del límite de temperatura y también a mano. Necesita el driver PawnIO (se instala desde «Temperaturas y pila»). La medición de 5 segundos y la comparación de cargadores muestran también esos datos.
- **Temperaturas y pila: batería de la laptop.** Cuánta capacidad conserva frente a la de fábrica, ciclos y estado de carga.
- **Temperaturas y pila: «Grabar registro».** Guarda las lecturas cada 2 segundos en un archivo para Excel; si el equipo se apaga de golpe, queda la última lectura.
- **Temperaturas y pila: aviso de ventilador parado.** Si uno que giraba baja a 0 RPM con el procesador o la gráfica calientes, lo marca en rojo y lo pone en el veredicto.
- **Temperaturas y pila: más datos de la gráfica.** Uso, velocidad y memoria de video ocupada (y consumo, si lo informa).
- **Info de Hardware: tiempos de cada módulo de RAM** (p. ej. CL16-18-18-39), si el driver PawnIO ya está instalado.
- Corregido: con dos ventanas leyendo sensores a la vez, cerrar una podía dejar a la otra sin datos o cerrar la Caja.

## 1.34.0
- **Herramienta nueva «Temperaturas y pila» (pestaña Sistema).** Muestra en vivo la temperatura del procesador y de la gráfica, la velocidad de los ventiladores y el voltaje de la pila de la placa, con el valor máximo y un veredicto: todo normal, caliente o pila por cambiar. También sale en el Informe completo.
  - Oculta las lecturas imposibles que dan las entradas de la placa sin sensor conectado.
  - Si el equipo no informa el voltaje de la pila (casi todas las laptops), busca en el registro de Windows saltos de fecha, un indicio de pila agotada.
  - El procesador, los ventiladores y la pila necesitan el driver PawnIO (Windows 10 u 11 de 64 bits). La Caja pregunta antes de instalarlo, descarga el oficial, comprueba que sea auténtico y al cerrar ofrece quitarlo.

## 1.33.8
- **«Bajar consumo de Defender» ahora avisa y queda marcado.** El cuadro que pide las carpetas a excluir podía quedar escondido detrás de la ventana, y entonces la acción se quedaba esperando sin avisar nada. Ahora se abre siempre delante; al terminar se comprueba si Windows aceptó los ajustes y se avisa de una forma u otra (aplicado, o rechazado por la «Protección contra manipulaciones» o por una directiva). Cuando está puesto, el botón sale marcado como «actual» y el estado muestra «Bajo consumo: ✔ puesto».

## 1.33.7
- **Si algo falla, la Caja ya no se cierra sin avisar.** Antes, un error inesperado en una herramienta mostraba el cuadro gris de Windows y la Caja se cerraba sin dejar rastro. Ahora avisa con un mensaje propio, sigue abierta y anota el detalle (versión, ventanas abiertas y dónde falló) en `%LOCALAPPDATA%\GigaTech\crasheos-caja.log`, para poder encontrar y corregir la causa.

## 1.33.6
- **Identidad del equipo: ahora también cambia el nombre de usuario.** La tarjeta «Imagen de usuario» pasa a ser «Cuenta de usuario» y trae «Cambiar nombre de usuario…». Es el mismo cambio que en «Cuentas locales»: la cuenta conserva su identidad (SID), sus archivos y permisos siguen siendo suyos, la carpeta `C:\Users` no se toca y, si tenía inicio de sesión automático, ofrece actualizarlo. Ahora avisa también si el nombre nuevo ya lo usa otra cuenta o un grupo.
- **Banco de logos con marcas conocidas.** Vienen incluidos 27 logos (Acer, AMD, Apple, ASRock, ASUS, Biostar, Compaq, Dell, Dynabook, Fujitsu, Gigabyte, Honor, HP, Huawei, Intel, Lenovo, LG, Medion, Microsoft, MSI, Panasonic, Razer, Samsung, Sony, Toshiba, Xiaomi y Zotac). Se agregan solos la primera vez que abres el banco; el botón «Marcas conocidas» repone los que falten. Nunca reemplazan un logo tuyo con el mismo nombre, y los que quites no vuelven solos.

## 1.33.5
- **Calculadora 1.0.2: ya no se sale de la pantalla** en modo lite ni en el completo. Se ajusta al área útil del monitor donde está (sin tapar la barra de tareas), también en pantallas de 1366×768 o con escala alta; si aun así no cabe, el contenido se reduce en vez de cortarse. Al instalarla desde el Kit se reemplaza la versión anterior.

## 1.33.4
- **Kit post-formateo: arreglado «sin internet y sin copia en la caché» en equipos recién formateados que sí tenían internet.** La Caja no encontraba winget (tras formatear todavía no está en el PATH, o App Installer no se ha registrado) y por eso no bajaba nada, ni siquiera los programas que se descargan directo de su web y no necesitan winget (AIMP, RustDesk, DirectX…).
  - Ahora busca winget también en el alias del usuario y en la carpeta de App Installer. Si falta, lo activa; si no se puede, lo instala desde el GitHub oficial de Microsoft (o desde la caché, sin internet) antes de empezar.
  - Los programas con descarga directa se bajan aunque no haya winget.
  - Los mensajes dicen la causa real: «sin internet», «sin winget» o «no se pudo descargar».
  - «Actualizar caché del Kit» guarda también el instalador de winget en `KitCache\_WinGet`, para ponerlo en equipos sin internet.

## 1.33.3
- **Optimizar Windows: deshacer un ajuste directamente desde la lista.** Si marcas un ajuste que ya está aplicado (✔) y la Caja guardó cómo estaba, el botón de abajo pasa a «Deshacer lo marcado (n)» y lo devuelve a como estaba, sin tener que entrar a la otra pantalla (p. ej. «Efectos visuales mínimos»). Con nada marcado, «Deshacer» sigue abriendo la lista para elegir.

## 1.33.2
- **Optimizar Windows: ahora se elige qué ajustes deshacer.** «Deshacer» ya no devuelve todo de golpe: muestra la lista de los ajustes que la Caja aplicó en este equipo y que se pueden devolver, con casillas. Marcas los que quieras (o «Marcar todo») y pulsas «Deshacer lo marcado»; antes de ejecutar pide confirmación con la lista. Los que no marques conservan su estado guardado para deshacerlos más tarde.

## 1.33.1
- **Kit post-formateo: ahora se puede pausar, saltar y detener.** Mientras instala aparecen tres botones: **Pausar / Reanudar** (congela el instalador actual y espera antes de pasar al siguiente), **Saltar este** (cancela el programa trabado con todos sus procesos y sigue con el siguiente) y **Detener** (cancela el actual y no instala más, pide confirmación). Sirve para cuando algo se cuelga, como WhatsApp esperando a la Microsoft Store. El tiempo en pausa no cuenta para el límite de espera.

## 1.33.0
- **Herramienta nueva «Cambiar IP» (pestaña Red).** Muestra IP, máscara, puerta, DNS y MAC del adaptador y avisa si Windows detectó un conflicto de IP. Pone IP fija o vuelve a automático, busca una IP libre, dice quién usa una IP, guarda perfiles y permite deshacer. Si antes había red y con el cambio no, restaura solo lo anterior.
- **«Buscar router»** para cuando cambió la puerta de enlace y no hay DHCP: pregunta en las redes que la PC ya usó y las comunes, después en todo 192.168.x y 172.16–31.x, dice cuál da internet y permite conectarse y abrir su página. Al terminar restaura la configuración que había.
- **Perfiles: ahora los construyes tú, paso a paso.** Una lista ordenable (agregar, editar, quitar, subir y bajar, y una casilla para saltarse un paso sin quitarlo) que se ejecuta de arriba abajo con la barra grande. Se guarda sola en el perfil elegido y puedes guardar perfiles con nombre, cambiar entre ellos y eliminarlos. Los perfiles de la 1.32.1 se convierten solos.
- **Pasos que puedes agregar:** punto de restauración, ajustes de Windows (Optimizar, los que elijas o «los recomendados»), rutas largas, plan de energía, nunca suspender, desactivar hibernación, pausar Windows Update, nombre del equipo, limpiar Windows, programas del Kit (los que elijas o «los recomendados»), programa de winget por su id, instalador propio (.exe/.msi con parámetros), programas predeterminados, informe del equipo, y pasos propios: comando de PowerShell, script (.ps1/.bat/.cmd), copiar archivos o carpetas y abrir una herramienta de la Caja como paso manual.
- Antes de ejecutar pide una confirmación con el orden de los pasos y otra para los delicados (ajustes, comandos, instaladores, copias), con los ajustes que no se pueden deshacer a la vista.
- **Info de Hardware: RAM soldada o reemplazable.** Cada módulo indica si es «Soldada» (LPDDR o chips en la placa, no ampliable) o «Reemplazable» (DIMM / SO-DIMM), deducido de lo que declara la BIOS; si no se puede saber, lo dice. Sale un chip en la tarjeta de RAM, la etiqueta en cada módulo y una línea «tipo de montaje» en Copiar, Guardar e Informe.
- **Info de Hardware: marca de la tarjeta de video.** Muestra el fabricante del chip (NVIDIA, AMD, Intel) aunque el nombre del driver no lo traiga, y la marca de la tarjeta o placa (ASUS, MSI, Gigabyte, etc.) cuando se reconoce.

## 1.32.3
- **«Todos»: arreglado de verdad el parpadeo de la barra de desplazamiento vertical.** Al repartir las columnas, cada prueba intermedia cambiaba el alto del contenido y encendía la barra, lo que disparaba otro reparto sin fin. Ahora el alto se fija una sola vez con el resultado final (medido: de ~4 cambios por segundo a ninguno).

## 1.32.2
- **«Todos»: la barra de desplazamiento vertical ya no parpadea.** Al aparecer la barra el reparto cambiaba, cabía, la barra desaparecía y volvía a empezar. Ahora el reparto no depende de si la barra está visible.

## 1.32.1
- **Perfiles rehechos: tú eliges qué se hace.** Cada ajuste de «Optimizar Windows» y cada programa del Kit se marca por separado (con «✔ instalado / aplicado» donde ya está). Lo que marcas se recuerda solo, por perfil; se puede **guardar como perfil nuevo** (p. ej. «Oficina»), cambiar de perfil desde la lista y eliminarlo (el de fábrica, «Equipo recién formateado», se restablece). Se ejecuta en orden y con las confirmaciones antes de empezar.
- **Cada herramienta tiene su propio icono en la barra de tareas** (color de su categoría y el símbolo de su tarjeta), en vez de la misma cajita para todas.
- **La barra de carga grande ya no tiembla**: el porcentaje y el título no se mueven al cambiar de dígitos y solo se redibuja cuando algo cambia.

## 1.32.0
- **Nueva pestaña «Perfiles»**, con el perfil **«Equipo recién formateado»**: una secuencia de pasos que se ejecutan uno tras otro con una barra de carga grande. Punto de restauración → rutas largas → Optimizar Windows (perfil GigaTech) → programas básicos del Kit → programas predeterminados → informe del equipo guardado en `C:\GigaTech\Informes`. Se marca o desmarca cada paso; pide una confirmación al empezar y otra para los pasos delicados (antes de arrancar, para no interrumpir después). Si un paso falla, sigue con el siguiente y al final da el resumen.
- **«Todos» ya no muestra barra de desplazamiento** si el contenido cabe compactando filas y columnas.

## 1.31.7
- **Menos textos repetidos al trabajar:** la barra bajo la cabecera ya no escribe «Trabajando…» ni repite lo que dice la propia ventana (Kit post-formateo, limpieza, drivers, USB, desinstalación y acciones). Solo anima y muestra el avance.

## 1.31.6
- **Kit post-formateo: barra de carga grande.** Al instalar aparece una barra con el porcentaje en grande, el programa que se está instalando y cuántos faltan; al terminar queda al 100 % con el resumen.

## 1.31.5
- **El Kit post-formateo guarda su registro** en `KitCache\registro-instalaciones.log` (junto a la Caja): lo que se instaló, lo que falló y por qué, con fecha y nombre del equipo. Cada instalación se agrega al final.

## 1.31.4
- **Info de Hardware: el modelo de la placa se copia con un clic**, igual que el número de serie (para buscar drivers o BIOS).

## 1.31.3
- **Kit post-formateo: Visual C++ 2015-2022 (x64 y x86) ya se reconoce como instalado.** Microsoft renombró el paquete a «Visual C++ v14 Redistributable» y el Kit lo seguía ofreciendo aunque ya estuviera puesto.
- **ImageGlass ya se reconoce como instalado.** Desde la versión 10 se instala como app (MSIX) y no sale en «Programas y características». También vuelve a dejar su acceso directo en el escritorio.
- **AIMP vuelve a descargarse.** El paquete de winget apuntaba a una versión que la web de AIMP ya borró; ahora se baja la última estable directamente de aimp.ru.
- **ImageGlass se instala sin buscar actualizaciones.**
- **PotPlayer se instala abriendo todo en una sola ventana:** un video nuevo reemplaza al que estaba abierto, en vez de abrir otra ventana.
- **Acceso directo en el escritorio más seguro.** Si el instalador tarda en crear su acceso en el menú Inicio, el Kit lo espera unos segundos; y si no lo crea, el Kit pone uno directo al programa (Chrome, Brave, 7-Zip, WinRAR, VLC, PotPlayer, AIMP, Sumatra, Notepad++, Zoom, CrystalDiskInfo, RustDesk).
- **Programas predeterminados:** ImageGlass se puede elegir para las imágenes aunque todavía no se haya abierto nunca.

## 1.31.2
- **«Hibernación reducida» ya se aplica** (Optimizar Windows). En equipos donde el archivo de hibernación tenía un tamaño personalizado, Windows rechazaba el cambio sin avisar y el ajuste quedaba sin aplicar; ahora se ajusta el tamaño primero y, si aun así falla, se muestra el motivo.

## 1.31.1
- **Optimizar Windows más fácil de leer:** cada ajuste es una línea corta con su ícono, los grupos van en dos columnas con su avance («2 de 5») y arriba se ve cuánto del equipo ya está optimizado (12/26). Qué hace cada ajuste se ve al pasar el mouse.

## 1.31.0
- **Nueva herramienta «Optimizar Windows»** (Rendimiento): las optimizaciones del Windows personalizado de GigaTech, para un equipo ya instalado. 26 ajustes en tarjetas por grupo (Windows Update, privacidad y publicidad, barra de tareas, Explorador, rendimiento, servicios y lo que se quita de Windows); cada uno dice si ya está aplicado.
  - **«Marcar perfil GigaTech»** deja marcado lo mismo que trae el ISO; se puede desmarcar lo que no convenga antes de aplicar. OneDrive no se marca si hay una cuenta iniciada, y el reconocimiento facial de Windows Hello va aparte (opcional).
  - Antes de aplicar se crea un **punto de restauración** y se guarda cómo estaba cada cosa: **«Deshacer»** lo devuelve (registro, servicios, tareas y energía). OneDrive y los componentes quitados no se deshacen.
  - Los ajustes de usuario se aplican a la cuenta actual y a las que se creen después. En Windows 11 no se fija la versión y la barra de tareas quita Widgets y Chat.

## 1.30.3
- **Las letras de la marca (Quadrillion y Arboria) se ven en cualquier PC.** Antes solo salían en equipos que tenían esas fuentes instaladas; en los demás, títulos y subtítulos aparecían con una letra común de Windows.

## 1.30.2
- **Quitar bloatware: el resultado ya no dice «0 de 12» cuando sí se quitaron.** Se contaba como «no quitada» cualquier app que Windows dejara preparada (Staged) en otra cuenta del equipo. Ahora una app cuenta como quitada si ya no está en esta cuenta ni se instala en las cuentas nuevas; si sigue instalada en otra cuenta, se dice en cuál.
  - Si una app no se deja quitar, se muestra el motivo que da Windows.
  - Cada paquete se quita por su nombre completo; si Windows no deja hacerlo para todos los usuarios, al menos se quita de la cuenta actual.
  - La lista ya no muestra apps que solo quedan preparadas y no están instaladas en ninguna cuenta.
- **Spotify ya no sale como «Recomendada» para quitar:** el Kit post-formateo la instala como recomendada.

## 1.30.1
- **Salud de discos: vida útil correcta en los SSD SATA.** Antes salía «Vida usada 0 %» en discos como el Hikvision E100 porque se tomaba el contador de Windows. Ahora se lee del SMART del propio disco (E7 vida restante, E9 de Intel, A9, B1 de Samsung o CA de Crucial), igual que ya se hacía con los NVMe.
- **Sin falsos amarillos en los atributos SMART:** un atributo ya no se marca «cerca del umbral» si sigue en su valor inicial (100/200) o si es un contador de errores que está en 0 (por ejemplo, «Errores de extremo a extremo» con umbral 90).

## 1.30.0
- **La Caja se actualiza sola desde internet.** La copia instalada revisa a los 20 segundos de abrir y cada 6 horas si hay una versión nueva; si la hay, muestra qué cambió y con «Actualizar» la descarga, se cierra y se abre ya actualizada (conserva todo lo tuyo).
- **Acerca de > Buscar actualizaciones** para revisar a pedido.
- Las versiones se publican en github.com/WeTeEfe/CajaGigaTech/releases (ahí también se puede bajar la última a mano).

## 1.29.0
- **Buscador de archivos: se ven los diseños de CorelDRAW, Illustrator y EPS** en las miniaturas y en la vista previa, aunque Corel o Adobe no estén instalados (se lee la imagen de muestra que guarda el propio archivo).
- **Registro de congelamientos:** si una ventana de la Caja deja de responder 2 segundos o más, se anota en `%LOCALAPPDATA%\GigaTech\congelamientos-caja.log` cuándo, cuánto duró y qué herramienta estaba abierta.

## 1.28.0
- **Progreso en la barra de tareas:** mientras una herramienta trabaja, su botón en la barra de tareas de Windows se llena en verde (o se anima si no se sabe cuánto falta), como el Explorador al copiar. Sirve para todas las herramientas: se ve aunque la ventana esté minimizada.
- **Clic derecho en la Caja en la barra de tareas:** muestra las últimas herramientas que usaste para abrirlas directo.
- **Buscador de archivos: dice quién tiene abierto lo que no se pudo eliminar** («Lo tiene abierto: WINWORD.EXE (PID 1234)»).

## 1.27.0
- **Buscador de archivos: abre al instante y se mantiene al día solo.** El índice se guarda en disco y, al abrir, solo se aplican los cambios que anotó Windows en su diario NTFS desde la última vez (menos de 1 s en vez de leer todos los discos). Si el diario se cortó, ese disco se vuelve a leer completo.
  - **En vivo:** con la ventana abierta, lo que se crea, renombra o borra aparece o desaparece de la lista en un par de segundos (si tienes algo seleccionado, solo se quitan los que ya no existen, para no moverte la lista).
  - **La mitad de memoria:** los nombres repetidos se guardan una sola vez (144 → 78 MB con 870 000 elementos) y la búsqueda compara cada nombre distinto una sola vez (más rápida).
  - «Reindexar» sigue leyendo todo de cero.

## 1.26.0
- **Kit post-formateo: WhatsApp y Spotify.** Se instalan desde la Microsoft Store sin abrirla, marcados como recomendados. Como son apps de la Store se actualizan solas y no se guardan en la caché, así que necesitan internet. Si ya están instalados, salen en «Ya instalado».

## 1.25.0
- **Escáner de LAN: ahora dice qué es cada equipo.** Nueva columna **Tipo** con icono: PC con Windows, impresora, cámara / DVR, grabador NVR, router, teléfono / tablet, TV / multimedia, NAS, Raspberry Pi, dispositivo inteligente, consola o teléfono IP. Al lado va la columna **Marca / modelo**.
  - **Fabricante por MAC** con la tabla oficial de la IEEE incluida en la Caja (40 000 marcas, funciona sin internet). Los teléfonos que ocultan su MAC salen como «Teléfono / tablet (MAC privada)».
  - **Modelo exacto por SNMP y UPnP:** las impresoras de red y muchos routers, TVs, cámaras y NAS dicen su modelo («HP · LaserJet Pro M404dn», «Dahua · DHI-NVR4108HS»).
  - **Impresoras por tipo:** de papel, **de tarjetas** (Evolis, Fargo, Datacard, Magicard, Zebra ZXP/ZC), **de etiquetas / tickets** (Zebra ZD/ZT, TSC, Bixolon, Epson TM) y **fotográficas** (DNP, HiTi, Mitsubishi). Las impresoras conectadas por USB no se ven: no están en la red.
  - **Impresoras de placas médicas** (Agfa DRYSTAR, Fujifilm DRYPIX, Konica DRYPRO, Carestream DryView, Codonics): se reconocen por el puerto DICOM (104 / 11112), su página web o SNMP. Si un equipo solo tiene abierto el puerto DICOM, sale como «Equipo médico DICOM (impresora de placas o PACS)».
  - Lee el **título de la página web** de cada equipo: muchas impresoras, cámaras y routers dicen ahí su modelo.
  - Más puertos para reconocer el tipo: DICOM, RTSP y los de Hikvision/Dahua/DVR, Chromecast, Samsung TV, iPhone, AFP y NAS.
- **Escáner de LAN mucho más rápido:** una red /24 se revisa en unos 5 segundos (antes, cerca de un minuto). Hace ping a todas las direcciones a la vez y lee la tabla ARP de Windows, así encuentra también los equipos que no responden al ping, como muchos teléfonos.
- **Barras de progreso con el estilo nuevo en toda la Caja:**
  - La **barra de la cabecera** («Trabajando…») de todas las ventanas ahora muestra el círculo con el arco que gira junto al texto. Si se conoce el porcentaje, el relleno lima avanza igual que antes.
  - La **barra grande** de Desinstalar programas, Restos, Instalar con rastreo, Respaldo de datos y rutas largas es ahora una tarjeta gris con el círculo. El arco gira mientras no se sabe cuánto falta y se llena como un anillo con el porcentaje, que se ve en grande a la derecha, con una línea de avance abajo. Al terminar se pone **verde con ✓**.
- El Escáner de LAN tiene la **franja con animación**: muestra el avance («192 de 254 direcciones») y al final el total con el resumen por tipo («3 teléfonos / tablets · 1 cámara / DVR · 1 PC…»).

## 1.24.0
- **Banner de resultado en más herramientas.** Al abrirlas, un círculo gira mientras revisan. Luego el resultado sale en grande y a color, con la respuesta práctica a la derecha:
  - **Salud de disco:** DISCO SANO / VIGILAR / DISCO FALLANDO, con el motivo del peor disco. ¿Cambiar el disco? NO / VIGILAR / SÍ, YA.
  - **Compatibilidad con Windows 11:** COMPATIBLE / CASI SEGURO / NO COMPATIBLE, con lo que falta. ¿Pasar a Windows 11? SÍ / PROBABLEMENTE / CON RUFUS (si solo fallan TPM, Secure Boot, UEFI o el procesador) / NO (si falta RAM, disco o 64 bits).
  - **Defender, UAC y Firewall:** PROTEGIDO / PROTEGIDO A MEDIAS / DEFENDER EN PAUSA / SIN ANTIVIRUS.
  - **Recuperar USB:** LIMPIA / ARCHIVOS OCULTOS / INFECTADA, con cuántas señales del virus y dónde. También gira mientras analiza y mientras limpia.
  - **Reparar red:** CON INTERNET / PROBLEMA DE DNS / SIN INTERNET, y dice dónde se corta (router o proveedor).
  - **Límite de CPU:** SIN MEDIR / SIN LÍMITE / ALGO LIMITADA / LIMITADA, según la última medición y el plan de energía.
- **Animación de carga en todas las franjas de resumen** (Limpiador, Desinstalar programas, Office, Bloatware, Drivers, Cuentas, Claves Wi-Fi, hosts, Respaldo…). Mientras leen, la franja se pone gris con el círculo girando, en vez del «…».

## 1.23.0
- Nuevo **Detector de CGNAT** (pestaña Red). Dice si el proveedor comparte tu IP pública con otros clientes (CGNAT). Con CGNAT no se pueden abrir puertos, así que no funcionan desde fuera las cámaras/DVR, los servidores ni el escritorio remoto directo.
  - Cruza cuatro pruebas: la **IP pública** y el proveedor, la **IP WAN del router** (si el router tiene UPnP), **en qué salto responde tu propia IP pública** (salto 1 = la tiene tu router) y la **ruta hacia internet** (un salto en 100.64.0.0/10 es CGNAT seguro).
  - El resultado sale en un **banner grande a color** (verde sin CGNAT, naranja doble NAT, rojo CGNAT) con icono y un recuadro «¿Abrir puertos?» que responde SÍ / NO / CON UN PASO EXTRA.
  - Resultado: Sin CGNAT, Doble NAT (módem + router en casa), CGNAT o CGNAT probable. Explica qué hacer en cada caso: pedir IP pública, modo puente, DMZ, DDNS o servicios sin puertos. Avisa si el equipo tiene IPv6 pública.
  - Pulsa una tarjeta para copiar su dato. «Copiar informe» copia todo para enviárselo al proveedor o al cliente.

## 1.22.9
- **Pausar Defender: ahora la pausa es completa y de verdad baja el consumo.** Antes, al pausar solo se apagaba la protección en tiempo real; Defender seguía lanzando sus exámenes programados y podía quedarse consumiendo CPU (hasta 2 núcleos fijos) aunque dijera «en pausa».
  - Al pausar se **desactivan también los exámenes programados** de Defender (y se vuelven a activar al reanudar), que eran los que mantenían el consumo.
  - Tras pausar, la Caja **comprueba que Defender no revirtió la pausa por su cuenta**. Si su «protección contra manipulaciones» repuso algún ajuste, lo avisa en vez de decir «✔ en pausa», y recuerda apagar esa protección para una pausa completa.
- **«Bajar consumo» mejorado para equipos flojos (4 GB).** Antes solo bajaba la CPU del examen; ahora quita lo que de verdad arrastra una PC vieja, sin quitar la protección en tiempo real:
  - **Quita los exámenes de recuperación** («catch-up»): el que Defender lanzaba en cuanto encendías una PC que estuvo apagada de noche, que era el que la dejaba inservible un buen rato.
  - El examen programado pasa a **poca CPU (factor 10) y solo cuando la PC está en reposo**, para que no estorbe mientras se usa.
  - No mira dentro de comprimidos ni archivos de red en el examen programado (más rápido, apenas baja la protección). El USB se sigue analizando.
  - Arreglada la hora del examen, que fallaba en los Windows nuevos (plataforma de Defender 26100+): ahora funciona en PCs nuevas y viejas.

## 1.22.8
- **La Caja en Windows 7.** La Caja necesita .NET Framework 4.8, que Windows 7 no trae: sin él, Windows muestra un error de .NET y no la deja abrir.
  - Nuevo **«Abrir Caja (Windows 7).exe»**, que va junto a la Caja. Está hecho con .NET 3.5, que sí viene en Windows 7, así que siempre arranca. Si el equipo ya tiene .NET 4.8, abre la Caja directo. Si no, lo instala desde KitCache sin internet, con el certificado raíz de Microsoft que les falta a los Windows 7 sin actualizar, y luego abre la Caja. Avisa si falta el Service Pack 1 o si el Windows es demasiado antiguo.
  - «Actualizar caché del Kit» ahora también descarga **.NET Framework 4.8** (instalador sin conexión, unos 115 MB). Además aparece en el Kit post-formateo.

## 1.22.7
- Recuperar USB, a partir del análisis del troyano de USB visto en noviembre de 2026. Es un virus de AutoIt que controla el PC a distancia: descarga y ejecuta programas y comandos de PowerShell que le manda su dueño.
  - **Revisa también el PC:** detecta la copia del virus que se queda en AppData, en ejecución o arrancando con Windows. Revisa la clave Run, los accesos `.lnk` de la carpeta Inicio y ahora también los **`.url`** (el virus usa `winlogoo.url`, que antes no se revisaba). Al limpiar el arranque, el programa del virus también va a cuarentena.
  - Reconoce las copias del virus por la marca que les pone: versión 0.0.0.0 y una empresa con nombre al azar. También reconoce los programas compilados con AutoIt que arrancan desde AppData, Temp o ProgramData.
  - Nueva opción **«Bloquear los servidores de virus conocidos»**: añade al archivo hosts el servidor de control de este troyano (`winmicrosoft.sytes.net`), con copia de seguridad del hosts. Así, si un PC ya está infectado, el virus no recibe órdenes.

## 1.22.6
- Recuperar USB: **detecta el virus que se disfraza de carpetas**, no solo el de accesos directos. Este virus mete todo en una carpeta oculta con nombre al azar (p. ej. «RpjLsDtaW») y deja en la raíz un `.exe` con el nombre e icono de cada carpeta o programa. Antes no se veía nada: buscaba la carpeta solo si tenía el nombre en blanco, y los `.exe` solo si se llamaban como una carpeta visible.
  - Marca como virus los `.exe` de la raíz que se llaman como algo escondido dentro de esa carpeta, y los grupos de 3 o más programas del mismo tamaño creados a la vez (cada copia tiene un hash distinto, pero miden igual).
  - Encuentra el cuerpo del virus dentro de la carpeta escondida: un programa con nombre al azar, como `lzAXrNifF.exe`, que no tiene disfraz en la raíz.
  - «Sacar los archivos de la carpeta escondida» ahora también funciona con esa carpeta de nombre al azar.

## 1.22.5
- Defender: **detecta cuando lo dejaron desactivado a fondo**, no solo en pausa. Pasa cuando optimizadores, «debloaters» o activadores ponen directivas como `DisableAntiSpyware` o `DisableAntivirus`, o dejan el servicio detenido o en manual. El panel lo explica («⚠ desactivado por directivas: el equipo está sin antivirus») y muestra qué directivas lo bloquean y cómo arranca el servicio.
- **«Reanudar Defender» ahora lo restaura** en ese caso: quita esas directivas, pone el servicio en automático, lo arranca y después reanuda la protección en tiempo real. Si Windows no deja arrancarlo, pide reiniciar. Si Defender está apagado solo porque hay un antivirus de otra marca, no lo fuerza: eso es lo normal.

## 1.22.4
- Defender: **«Reanudar» y «Pausar» ya no muestran un bloque de XML** (`#< CLIXML…`) cuando el servicio de Defender tarda en responder (error 0x800106ba). Ahora esperan hasta unos 20 segundos a que responda y dan un mensaje claro. Los errores de PowerShell de todas las herramientas se muestran como texto legible, sin XML.

## 1.22.3
- **Ventanas mejor aprovechadas en Full HD:**
  - Al abrirse, las ventanas crecen en alto lo que haga falta para mostrar todo sin barra de desplazamiento, sin pasarse de la pantalla y una sola vez. Antes muchas quedaban anchas y bajas, como Microsoft Store, que cortaba «Bloqueos».
  - **Programas predeterminados** reparte las categorías **en dos columnas** (Imágenes junto a Video, Música junto a Comprimidos…). Ya no queda media ventana vacía y se ve todo de una vez.
  - Herramientas de Windows y Quitar bloatware: **4 tarjetas por fila**. Editor de hosts: 3. Desinstalador de Office: ventana más estrecha, sin hueco a la derecha.
- Info de Hardware: **N° de serie de la placa, BIOS y N° de serie del equipo se copian con un clic**. Llevan un icono de copiar a la derecha, y abajo se ve lo que se copió. De la BIOS se copia solo la versión, sin la fecha, lista para buscarla en internet. Las demás filas ya no se copian al hacer clic sin querer; «Copiar todo» sigue copiando el informe completo.
- Control de Windows Update:
  - Nuevo modo **«Solo drivers»**: Windows deja de descargar e instalar actualizaciones por su cuenta y se queda en su versión actual, pero **los drivers sí llegan**, solos al conectar un dispositivo nuevo. No usa la pausa ni excluye los drivers, porque las dos cosas los frenaban. Sin icono ni avisos junto a la hora.
  - Nuevo botón **«Instalar drivers pendientes»**: le pide a Windows Update solo los drivers que faltan, los instala y avisa si hay que reiniciar. No instala parches de Windows. Funciona en cualquier modo menos en «Bloqueo total».
  - **«Bloqueo total» ahora también bloquea los drivers** aunque Windows Update se vuelva a encender: los excluye y no los busca en internet al conectar un dispositivo. «Reactivar todo» lo deshace.
  - **Arreglo importante:** la pausa de «Postergar 1/5/10 años» se guardaba en una clave del registro que Windows no lee, así que la pausa no tenía efecto (solo funcionaban el aplazamiento y la versión fijada). Ahora se guarda donde corresponde y se borra la clave equivocada. **En los equipos postergados con versiones anteriores, vuelve a aplicar la postergación.**
  - Al postergar y al bloquear **desaparecen el icono de Windows Update junto a la hora y el aviso de «faltan actualizaciones importantes»**. «Quitar la postergación» y «Reactivar todo» los vuelven a mostrar.
  - «Bloqueo total» también desactiva **Windows Update Medic** (`WaaSMedicSvc`), que volvía a encender los servicios por su cuenta, y cambia el inicio de los servicios en el registro además de con `sc.exe`. «Reactivar todo» los deja como vienen en Windows.
- **«Bloqueo total» y «Reactivar todo» muestran una línea clara por servicio** («✔ Windows Update (wuauserv): desactivado y detenido») en vez de la salida cruda de `sc.exe`. Ya no sale «ERROR 1062» cuando el servicio ya estaba detenido, y se espera a que UsoSvc termine de detenerse (suele quedarse unos segundos en «Stop Pending»).

## 1.22.2
- Desinstalar programas: casilla **«Crear punto de restauración antes»**. Viene **desmarcada**, porque el punto tarda y casi nunca se usa, y recuerda lo que elijas. Sin ella se empieza a desinstalar directamente; la copia del registro de los restos borrados se sigue haciendo siempre.

## 1.22.1
- **Ventana de restos, rediseñada** con el mismo estilo que «Desinstalar programas»:
  - Franja de resumen: cuántos restos hay marcados, cuántos son seguros, cuántos para revisar y cuánto disco ocupan. Avisa si marcaste alguno «Revisar».
  - Barra lateral para filtrar: Todos / Seguros / Para revisar, por tipo (archivos, registro, servicios, tareas) y, si se limpiaron varios programas, por programa.
  - Tarjetas **agrupadas por tema**: carpetas y archivos, accesos directos, registro del programa, tipos de archivo y clic derecho, objetos COM, Windows Installer, arranque, firewall, servicios, tareas, cachés de Windows, «anotado por el rastreo» y «creado a la misma hora». Cada grupo dice cuántos restos tiene y cuánto ocupa.
  - Al pasar el ratón por una tarjeta se ve por qué se propone. Con clic derecho se abre su ubicación (Explorador o Editor del Registro, directamente en la clave) o se copia la ruta.
  - El botón de borrar es rojo y dice cuántos va a eliminar.
- Las tarjetas comparten las fuentes: las listas con cientos de elementos ya no gastan miles de recursos gráficos de Windows.

## 1.22.0
- **Desinstalar programas, rediseñado.** Barra lateral con **vistas** (Todos, Nuevos en 30 días, Grandes de más de 500 MB, Con rastro, Rotos o huérfanos, Sistema y actualizaciones) y **categorías** que se detectan solas por nombre y editor: Navegadores, Comunicación, Oficina y PDF, Multimedia, Diseño, Desarrollo, Juegos, Acceso remoto, Utilidades, Seguridad, Impresoras, Drivers, Runtimes, Herramientas GigaTech y Otros. Cada una lleva su contador.
- Los programas salen como **tarjetas con su icono real**, editor, versión, fecha y tamaño, y una etiqueta: **Roto** (su desinstalador o carpeta ya no existen), **Rastro** o **Nuevo**. En «Todos» salen agrupados por categoría con el total de cada grupo.
- Se marcan con un clic (ya no hace falta Ctrl o Mayús). Lo marcado se conserva al cambiar de vista. La franja de arriba muestra cuántos van y cuánto ocupan, y el botón dice «Desinstalar (3)».
- Buscar por nombre o editor, ordenar por nombre, tamaño, fecha o editor, y botón «Desmarcar».
- Clic derecho en un programa: desinstalar solo ese, abrir su carpeta o buscarlo en internet.

## 1.21.1
- **Instalar con rastreo, 4 veces más rápido:** la foto del registro (512 000 claves) baja de 12 s a menos de 3 s. Lee el registro con la API directa de Windows y en paralelo con todos los núcleos.
- **Desinstalar varios programas a la vez, unas 4 veces más rápido:** primero se ejecutan todos los desinstaladores y después se lee una sola vez el registro de tipos de archivo y COM para buscar los restos de todos (10 programas: de unos 21 s a unos 5 s). Además, los destinos de los accesos directos y las tareas programadas se recuerdan mientras no cambien. Los restos encontrados son exactamente los mismos.

## 1.21.0
- Nueva herramienta **«Instalar con rastreo»** (Programas, y botón en «Desinstalar programas»). Antes de instalar toma una foto del registro y marca el diario NTFS de cada disco; al terminar compara las dos fotos y anota **exactamente** lo que creó el instalador: carpetas, archivos, claves, valores (arranque, firewall, «Abrir con»…), servicios y tareas programadas. Se guarda en `C:\ProgramData\GigaTech\Rastros`.
- Al desinstalar un programa que tiene rastro (columna **«Rastro» ✔**), todo lo anotado sale como resto «Seguro». Lo que cae dentro de Windows (DLL en System32, drivers) sale como «Revisar», porque puede ser compartido.
- Programas **sin rastro** (los que la Caja ve por primera vez, también en modo portable): ahora también se busca lo que se creó **a la misma hora** que la carpeta del programa (carpetas, accesos, claves, servicios, tareas y el diario NTFS si todavía llega). Encuentra restos con otro nombre, como la clave con GUID de las apps Electron. Sale como «Revisar», y se descarta lo que es de otros programas instalados. Si en esos minutos se instalaron varios programas a la vez (PC recién formateado), solo se propone lo que también coincide por nombre.

## 1.20.0
- **Una sola Caja abierta.** Si ya está abierta y la vuelves a abrir, sale al frente la que ya estaba en vez de abrir otra. Las herramientas sueltas del clic derecho siguen funcionando aparte.
- Desinstalar programas, **búsqueda de restos mucho más completa**: además de buscar por el nombre, ahora busca todo lo que en Windows apunta a la carpeta del programa:
  - objetos COM y bibliotecas de tipos;
  - entradas y extensiones del clic derecho, como las de WinRAR o Git;
  - tipos de archivo y protocolos propios (`VLC.mp4`, `tg://`, `teamviewer8`); si el programa solo le cambió las acciones a un tipo de Windows (por ejemplo `DVD`), se quita solo su acción y no la clave;
  - «Abrir con», reglas del firewall, la caché de nombres de Explorer, el historial de compatibilidad y el estado de arranque del Administrador de tareas;
  - registro de Windows Installer huérfano y tareas programadas, que se respaldan en XML antes de borrarlas;
  - accesos en todo el menú Inicio, en la barra de tareas anclada y en la carpeta del menú que queda vacía.
- Revisa también el registro de los **otros usuarios con sesión abierta**, no solo el del usuario actual.
- Mejor detección de la carpeta del programa: usa la ruta de Windows Installer, la que guardan Inno Setup y otros instaladores, y sube un nivel si el desinstalador está en `uninst\` o `remove\`.
- Desinstaladores **NSIS** (OBS, VLC, TeamViewer…): se ejecutan con `_?=` para que la Caja espere de verdad a que terminen. Con Inno y NSIS, además, se espera a las copias que lanzan en %TEMP% antes de buscar restos.
- Antes de desinstalar se crea un **punto de restauración**, si Restaurar sistema está activo.
- Los archivos en uso se reintentan un momento antes de dejarlos para borrar al reiniciar.

## 1.19.0
- Buscador de archivos: **«Contraer» en lista o en árbol**. En lista, como antes: todas las carpetas una debajo de otra con su ruta completa. En árbol, por niveles: primero los discos o las carpetas de arriba, cada una con el total de lo que hay dentro; clic para ir abriendo solo la que interesa. Las carpetas que solo llevan a otra se juntan en una fila (`C:\Users\Win10\Pictures`) y, si arriba hay una sola rama, se abre sola. Viene en árbol por defecto.
- Nuevo orden **«Agrupar por carpeta · más archivos primero»**: las carpetas con más resultados salen arriba (en el árbol, dentro de cada nivel).
- Casilla **«Ocultar carpetas del sistema»**: quita lo que está dentro de Windows, Program Files, ProgramData, AppData, node_modules, .git, la Papelera y otras carpetas del sistema o de programas. «Limpiar filtros» la desmarca.
- Clic derecho › **«Buscar solo en esta carpeta»** (en una carpeta, en su encabezado o en un archivo: su carpeta). Abajo aparece el chip «📁 Solo en: … ✕»; clic en él para volver a buscar en todo. También sale con cualquier ubicación elegida en «Ubicación».

## 1.18.6
- Buscador de archivos: nueva casilla **«Contraer carpetas»** (debajo de «Orden», con «Agrupar por carpeta»). Muestra solo las carpetas que tienen lo que buscas, con cuántos archivos tiene cada una, sin las miniaturas ni los archivos. En miniaturas, las carpetas contraídas se ponen una al lado de otra.
- Miniaturas más rápidas: las que Windows ya tiene en su caché salen al instante (antes esperaban detrás de las que hay que leer del archivo); se usan tantos hilos como núcleos (de 3 a 6) y, al llenarse la memoria de miniaturas, se reutilizan las más antiguas en vez de borrar todas y volver a generar las que estaban a la vista.
- Fotos JPG de cámara o celular: se usa la miniatura que la cámara guarda dentro del archivo (bloque EXIF, en los primeros 64 KB) sin leer la foto entera. Los celulares guardan una de 512 × 384, que ya alcanza para la casilla: esas fotos no se leen nunca completas. Si la incrustada es chica (160 × 120), se muestra mientras se genera la de calidad. Respeta la orientación (fotos verticales derechas).
- Discos mecánicos: las fotos que sí hay que leer enteras se leen de a una por disco (antes 3 o más a la vez hacían saltar el cabezal y todo iba más lento). En SSD no hay límite. Mientras espera, se siguen atendiendo las miniaturas rápidas.
- Clic en el encabezado de una carpeta para abrirla o cerrarla una por una (en la lista también con ← y →). Para abrir la carpeta en el Explorador: clic derecho › «Mostrar en el Explorador».

## 1.18.5
- Todos los cuadros de mensaje (confirmaciones, avisos y errores) tienen el estilo GigaTech: fondo oscuro, logo, título grande y botones redondeados, con el principal a la derecha y en rojo si la acción es peligrosa. Ya no sale el cuadro gris de Windows.
- «Acerca de» con chip de versión y botón «Novedades», que muestra este historial.
- Al abrir una versión nueva de la Caja, avisa una vez lo que cambió.

## 1.18.4
- Buscador de archivos: con pocos resultados en miniaturas agrupadas por carpeta (p. ej. «biodi»), la barra de desplazamiento volvía arriba sola y no dejaba bajar. La lista se recalculaba sin parar cada 250 ms porque la barra aparecía y desaparecía al recolocar las filas. Ya se queda donde la dejas.

## 1.18.3
- Kit post-formateo: los programas de uso diario (Chrome, Brave, 7-Zip, WinRAR, VLC, PotPlayer, AIMP, Sumatra, ImageGlass, Notepad++, Zoom, CrystalDiskInfo, RustDesk) ahora dejan **acceso directo en el escritorio** al instalarse. Los instaladores silenciosos solo lo ponen en el menú Inicio: la Caja copia ese acceso al escritorio público, salvo que ya haya uno al mismo programa. Runtimes, librerías y códecs no llevan acceso.

## 1.18.2
- Calculadora: se instala en `C:\Program Files\GigaTech\Calculadora.exe`, la misma ruta que la imagen de Windows (antes iba en una subcarpeta y los accesos de la imagen no la encontraban). Una PC de imagen ya sale como instalada. Si ya hay un acceso que apunta a la Calculadora, no se crea otro. Al reinstalar se quita la copia de la subcarpeta con sus accesos.
- Desinstalar la Caja ya no se lleva la Calculadora (antes borraba toda la carpeta `Program Files\GigaTech`).

## 1.18.1
- **Calculadora científica · GigaTech** (nuestro proyecto `Utilidades\Calculadora`) en el **Kit post-formateo**, como programa para instalar. Va incluida en la Caja (versión pequeña de 580 KB en vez de 71 MB), así que no depende de la caché ni de internet. Acceso en Inicio y en el escritorio, y sale en «Agregar o quitar programas» para desinstalarla. Necesita .NET Desktop Runtime 8: si falta, el Kit lo instala antes (desde la caché o con winget). Sus datos siguen en `%AppData%\Calculadora`.
- `compilar.ps1` vuelve a generar la Calculadora desde su proyecto en cada compilación.
- «Pausar Defender por completo» con la Protección contra manipulaciones activa: abre Seguridad de Windows y **espera** (hasta 5 min) a que el técnico la desactive; en cuanto lo hace, sigue sola con la pausa (antes terminaba enseguida y había que volver a pulsar).
- Estado de Defender: con la protección en tiempo real apagada, «Antivirus» ahora dice «en pausa» en vez de «activo» (Windows sigue reportando el motor como activo aunque esté pausado).

## 1.18.0
- Las 4 herramientas que eran programas aparte ahora van **dentro de la Caja** (ya no salen en gris si falta el .exe):
  - **Recolectar Diagnóstico**: ventana propia con «Recolectar ahora» y «Abrir carpeta del archivo». Usa el mismo script (incluido en la Caja); el .json se guarda junto a la Caja si es portable, o en `C:\GigaTech\Diagnósticos` si está instalada (misma ruta en todas las PCs, sin tocar el escritorio del cliente). «Cambiar carpeta…» permite guardarlo en una USB.
  - **Respaldo de Impresoras**: el mismo programa de siempre (script incluido, se saca a `C:\ProgramData\GigaTech\Scripts` al abrirlo), con su tarea que completa las impresoras USB pendientes. Los respaldos van junto a la Caja si es portable, o a `C:\GigaTech\Respaldos de impresoras` si está instalada (el programa deja elegir otra carpeta).
  - **Limpiador de Autodesk**: reescrito en C# con los mismos 7 pasos del limpiador anterior (procesos, desinstalar productos, servicios, Windows Installer, registro con COM/asociaciones/arranque, tareas, archivos y accesos directos). Muestra lo que encuentra antes de limpiar, tiene las mismas opciones (FlexNet, carpetas de Desktop Connector, desinstaladores propios) y avisa al terminar con el resumen.
  - **Sin Suspensión**: el vigilante de LDPlayer corre dentro de la Caja (`CajaGigaTech.exe --vigilante`, oculto). Nuevo «Arrancar el vigilante con Windows» (tarea al iniciar sesión). Detener también para las versiones anteriores (SinSuspension.exe o sin_suspension.pyw); nunca corren dos a la vez.
- Instalar/actualizar: si el vigilante corre desde la Caja instalada, se detiene para reemplazar el .exe y se vuelve a arrancar (antes la actualización habría fallado por archivo en uso). Desinstalar también lo detiene y quita su tarea de inicio. Las versiones anteriores del vigilante (SinSuspension.exe, .pyw) no se tocan.
- Actualizar con la Caja instalada abierta: ahora avisa, la cierra (normal y, si no responde, a la fuerza) y sigue con la instalación, en vez de fallar con «archivo en uso».
- Desinstalar borra toda la carpeta de Program Files, con la caché del Kit (dice cuánto ocupa antes de confirmar). Los diagnósticos y respaldos de C:\GigaTech no se borran.
- «Arrancar el vigilante con Windows» desde una Caja portable ofrece instalar la Caja primero, para que la tarea de inicio apunte a una copia fija.

## 1.17.0
- La Caja abre en la nueva vista **Todas**: las 44 herramientas a la vista a la vez, en columnas por categoría, sin plegar nada ni bajar. Un clic abre la herramienta; abajo se lee para qué sirve la que se señala.
- **Buscador** con el cursor ya puesto: se escribe y lo que no coincide se apaga en su sitio (nada cambia de lugar). Sin tildes ni mayúsculas y con varias palabras («wifi clave»). Enter abre la marcada, flechas arriba/abajo y a los lados cambian de resultado, Esc borra. **Ctrl+F** vuelve a «Todas» desde cualquier categoría.
- **Recientes**: junto al buscador, las últimas herramientas abiertas (desde «Todas», las tarjetas o el clic derecho), un clic y se abren. Se guardan en `%AppData%\GigaTech\recientes.txt`.
- Las categorías de siempre siguen en el menú lateral. Ventana del lanzador de 1160×640 para que quepan las 4 columnas.
- **Aviso de «Terminado»** en todas las tareas con progreso: ventana con el resultado (✔ verde o ⚠ ámbar si hubo problemas), cuánto tardó y a qué hora terminó; si la Caja estaba detrás de otra ventana, parpadea en la barra de tareas y suena. Está en todas las herramientas de botones (Reparar Windows, Red, Seguridad, Windows Update, Drivers, Store, Explorer, Impresión, Ajustes…) y en Limpiador, Bloatware, Kit post-formateo, caché del Kit, Limpiador de drivers, Respaldo y restauración, Desinstalar (y borrado de restos), Recuperar USB, Programas predeterminados, Desinstalador de Office, DNS y escáner de LAN. Las acciones instantáneas que salen bien solo lo indican abajo, sin ventana; los análisis solo avisan si tardaron.
- **Reparar Windows dice el resultado** en palabras: SFC (sin daños / reparó / no pudo reparar / reparación pendiente), DISM comprobar (sana / reparable / no reparable), DISM reparar (reparada / faltan archivos de origen 0x800f081f), chkdsk (disco bien / encontró errores) y chkdsk programado (confirmado leyendo la respuesta y el arranque de Windows). Cada uno con el paso siguiente recomendado. La reparación completa resume DISM y SFC juntos.
- **Opciones de encender/apagar marcadas**: el botón de la opción que está puesta ahora sale en verde con «✔ … · actual» (se revisa al abrir y después de cada acción). En Ajustes rápidos (plan, núcleos, hibernación, inicio rápido, suspensión, transparencias, rutas largas), Defender/UAC/Firewall, Control de Windows Update (qué plazo está puesto, sin postergación o bloqueo total) y Sin Suspensión.
- Los valores de energía también se leen en Windows en inglés.

## 1.16.2
- Limpiador de drivers: nueva sección **Respaldos de drivers quitados**, una tarjeta por limpieza anterior (fecha, cantidad de drivers y tamaño). Vienen marcados los de más de 30 días; el más reciente nunca viene marcado (sirve para deshacer la última limpieza). Se borran con «Limpiar lo marcado» y suman al espacio a liberar.

## 1.16.1
- Limpiador de drivers, más seguro con impresoras y aparatos desconectados:
  - Un driver cuenta como «en uso» si lo tiene asignado cualquier dispositivo que Windows recuerde (conectado o no: impresora apagada, disco externo guardado…) o si lo usa una impresora instalada. Antes solo se miraban los conectados.
  - Todo lo que es de una impresora instalada (por modelo o marca, en cualquier tipo: cola, impresora, escáner, utilidad) va a un grupo aparte «Impresoras y escáneres», sin marcar y con aviso. Las impresoras por red o Wi-Fi tienen la cola activa: no salen como fantasma y no se tocan.
  - Los tipos delicados (red, sistema, procesadores) muestran un aviso de cuándo conviene quitarlos.

## 1.16.0
- Nueva herramienta **Limpiador de drivers** (Reparación):
  - Versiones antiguas del almacén de drivers: de cada driver (mismo .inf, fabricante y clase) conserva la más nueva y nunca toca las que usa un dispositivo conectado (aunque haya otras más nuevas). Muestra el espacio que libera cada una. Antes de quitar cada driver lo exporta a `C:\ProgramData\GigaTech\Drivers quitados\<fecha>` (se reinstala con «Restaurar drivers desde carpeta» de la herramienta Drivers) y lo quita sin forzar: si Windows lo considera en uso, no lo quita.
  - Dispositivos fantasma (desconectados que Windows sigue recordando: USB, letras de unidad, discos, HID, celulares, impresoras…), agrupados por tipo: los seguros vienen marcados y los delicados (sistema, procesadores, red…) sin marcar. Si se vuelven a conectar, Windows los reinstala. Requiere Windows 10 2004 o más nuevo.

## 1.15.0
- Clic derecho con **rutas largas** (más de 260 caracteres, el error «el nombre es demasiado largo»), en cualquier PC y sin depender del ajuste de Windows:
  - «Copiar a carpeta…» y «Mover a carpeta…»: si algo pasa del límite (en el origen o como quedaría en el destino) lo hace la Caja con ventana de progreso y Cancelar; si todo es corto siguen los cuadros de Windows. Al mover dentro del mismo disco es instantáneo; entre discos copia y solo borra el origen si todo salió bien. Si ya existe, pregunta: reemplazar, guardar con otro nombre o saltar.
  - Nuevo «Renombrar (admite rutas largas)…»: acortar el nombre de una carpeta arregla las rutas de todo lo que tiene dentro.
  - Nuevo «Borrar (admite rutas largas)»: borra definitivamente (la Papelera tampoco admite rutas largas), con confirmación.
- Para que aparezcan las dos acciones nuevas hay que marcarlas en «Menú del clic derecho» y pulsar Aplicar.

## 1.14.1
- Ajustes rápidos: nuevo grupo **Archivos** con «Activar / Desactivar rutas largas» (LongPathsEnabled), para el error «el nombre es demasiado largo». Sirve para los programas que lo admiten (7-Zip, robocopy, PowerShell, programas modernos y la propia Caja); el Explorador de Windows sigue con el límite de 260 caracteres. El estado se ve arriba.

## 1.14.0
- Nueva herramienta **Recuperar USB** (Seguridad), contra el virus de accesos directos, más completa que USB Show: detiene los procesos del virus (los que corren desde la USB y los scripts wscript/cscript/mshta), quita del arranque de Windows lo que lance scripts o apunte a la USB, mueve a **cuarentena** (no borra) los accesos directos falsos, scripts, autorun.inf y programas disfrazados de carpeta, saca los archivos de la carpeta sin nombre donde el virus los esconde (sin pisar nombres repetidos), muestra todo lo oculto, vacuna la USB (carpeta autorun.inf protegida), desactiva la reproducción automática y puede analizar la USB con Windows Defender. Al terminar vuelve a analizar y abre la USB. Detecta sola cuando se conecta o se quita una USB.
- La cuarentena queda en `C:\ProgramData\GigaTech\Cuarentena USB\<fecha>` con un registro.txt de dónde estaba cada cosa (y las entradas de arranque quitadas, para restaurarlas a mano).
- La Caja usa el manejo moderno de rutas de .NET (rutas `\\?\` y largas): sin esto, la carpeta del virus (nombre U+00A0) se confundía con su carpeta padre.

## 1.13.1
- Programas predeterminados: la sección Navegador dice cuál está puesto y muestra una tarjeta por cada navegador instalado; al pulsarla, Configuración se abre en la página de ese navegador (Windows 11) y al volver a la Caja se revisa otra vez.
- PDF protegido: en lugar de mandar a Configuración, abre la ventana de Windows «¿Cómo quieres abrir este archivo?» con un PDF de prueba; se elige el programa, se marca «Usar siempre» y la tarjeta se actualiza al cerrarla. Antes de abrirla se anotan los lectores instalados en la lista de Windows (Sumatra PDF no salía porque no se anota solo).

## 1.13.0
- Nueva herramienta **Programas predeterminados** (Programas): elige con qué se abren las imágenes, el video, la música, los comprimidos, los textos y los PDF (ImageGlass, VLC, PotPlayer, AIMP, 7-Zip, WinRAR, Notepad++, Sumatra PDF). Hace lo que los instaladores no pueden: escribe la elección del usuario con la firma que exige Windows, y después comprueba extensión por extensión que quedó bien.
- En Windows con la protección UCPD (Windows 11 y Windows 10 actualizados), PDF y navegador solo se cambian desde Configuración: la herramienta lo indica y abre esa pantalla.
- Kit post-formateo: al terminar ofrece dejar como predeterminados los programas que acaba de instalar.

## 1.12.0
- Kit post-formateo, para juegos y equipos antiguos: **OpenAL**, **XNA Framework 4.0** y **NVIDIA PhysX (antiguo)**. No vienen marcados (solo hacen falta en equipos para juegos).
- Caché del Kit: instala paquetes que vienen en .zip (los descomprime y ejecuta el instalador que traen dentro, en silencio).

## 1.11.0
- Kit post-formateo: nuevos **Visual C++ 2005, 2008, 2010, 2012 y 2013** (x86 y x64), los que piden programas y juegos antiguos (errores tipo «falta MSVCR100.dll»), y **.NET Desktop Runtime 6, 9 y 10**. Todos recomendados y con caché.
- Caché del Kit: se lee bien el tipo de instalador aunque el manifiesto describa lo instalado con otro tipo (antes un .exe se intentaba abrir con msiexec), y los parámetros silenciosos se pasan en el orden de winget sin perder comillas (Visual C++ 2005).

## 1.10.0
- Kit post-formateo: nuevo **DirectX (junio 2010)**, el paquete completo oficial de Microsoft (d3dx9/10/11, XInput, XAudio, XACT) que piden juegos y programas antiguos. Se descarga directo de download.microsoft.com, se guarda en la caché y se instala en silencio sin internet. DirectX 12 viene con Windows y se actualiza solo con Windows Update.
- Kit post-formateo: nuevo **.NET Framework 3.5** (incluye 2.0 y 3.0), que se activa como característica de Windows con DISM. Necesita internet y no se guarda en la caché.
- Kit post-formateo: nuevo **RustDesk** (escritorio remoto). No está en winget: se baja la última versión publicada en GitHub (.msi), se guarda en la caché y se instala en silencio.
- DirectX y .NET 3.5 se detectan aunque no salgan en «Programas y características» (DirectX por sus DLL y .NET 3.5 por el registro).

## 1.9.1
- Al abrir el .exe, la ventana de instalación compara la versión instalada con la del archivo: «Actualizar de vX a vY» solo si el archivo es más nuevo; si es la misma versión ofrece «Abrir la Caja instalada» (y reinstalar como opción); si la instalada es más nueva lo avisa. Sin Caja instalada solo ofrece Instalar o Portable.
- Al terminar de actualizar se confirma de qué versión a cuál se pasó. La versión queda en «Aplicaciones y características» y en las propiedades del .exe.

## 1.9.0
- Categorías reorganizadas en 9 (antes 7, con Mantenimiento sobrecargado): Sistema, Discos, Programas, Reparación, Respaldos, Seguridad, Red, Rendimiento y Utilidades. Cada una con su icono en el menú lateral.
- Kit post-formateo y Actualizar caché: cada programa muestra su logo real (incrustado en la Caja); los ya instalados lo muestran apagado. La versión en caché va en la descripción.
- Lanzador de 980×600 con el botón de instalar alineado a la derecha.

## 1.8.0
- Kit post-formateo con caché: con internet descarga la última versión de cada programa a `KitCache\<ID>\` (junto a la Caja, portable o instalada) y la instala desde ahí en silencio; sin internet usa la copia de la caché. Si el instalador de la caché falla y hay internet, prueba con `winget install`.
- Nueva herramienta «Actualizar caché del Kit» (Mantenimiento): muestra qué hay en caché (versión y tamaño) y descarga o actualiza lo marcado. Al instalar la Caja por primera vez ofrece abrirla.
- Lista del Kit: Brave, Sumatra PDF (en lugar de Adobe Reader), PotPlayer, AIMP, ImageGlass, K-Lite, WebView2; quitados LibreOffice, AnyDesk, Telegram y Firefox. RustDesk, EqualizerAPO y Peace no están en winget y quedaron fuera.
- Los programas ya instalados se agrupan al final, en gris. Tarjetas en 3 columnas en toda la Caja y lanzador más ancho (3 mosaicos por fila).

## 1.7.1
- Limpieza de código sin cambios visibles: se quitó código que ya nadie usaba tras los rediseños (el antiguo dibujador de informes en cuadro de texto, auxiliares de botones laterales, campos y propiedades sin uso).

## 1.7.0
- Progreso visible en TODAS las ventanas: la barra de la cabecera ahora es una barra gráfica de verdad (relleno, porcentaje y el texto de lo que se está haciendo; con animación cuando no se conoce el porcentaje). Las acciones de Reparar Windows, SFC, DISM y chkdsk pasan su porcentaje real a la barra; el Limpiador, Bloatware y Kit post-formateo muestran en qué elemento van.
- Salud de disco, detalles técnicos al estilo CrystalDiskInfo: tabla SMART completa (ID, atributo, actual, peor, umbral y valor bruto en hexadecimal, con punto de color por estado) para discos SATA, y el registro de salud real para discos NVMe (reserva disponible, vida usada, total leído y escrito, comandos, apagados inesperados, errores de integridad…). Más datos de cabecera: modelo, firmware, serie, capacidad en bytes, unidades, velocidad de rotación. En NVMe la vida usada sale del propio disco.
- Respaldo de datos del cliente: los tamaños se calculan solos al abrir y al cambiar de usuario (se quitó «Calcular tamaños»); arriba se ve cuánto se copiará y cuánto espacio libre hay en el destino (con aviso si no cabe). Al respaldar o restaurar hay una barra con porcentaje y bytes copiados, y cada tarjeta muestra su propio resultado (✔ tamaño y archivos, o ⚠ con errores) en vez de un registro de texto; el resumen final y «Abrir carpeta del respaldo» aparecen al terminar. El detalle técnico queda plegado en «Ver detalle».
- Desinstalar programas: al borrar los restos se ve EN VIVO cada archivo, clave y servicio que se elimina (una línea por elemento), el elemento actual, una barra con porcentaje y contador («1.380 de 2.500») y el tiempo. Mientras se desinstala o se buscan restos, una barra indica la etapa y, en el borrado en masa, el avance por programas. Se guarda el registro completo junto a la copia del registro.

## 1.6.1
- Desinstalador de Office con interfaz de tarjetas: los productos detectados y las cuatro opciones (conservar licencia, borrar configuración de usuario, punto de restauración, exportar claves) como tarjetas marcables, con las recomendadas y la de «Con cuidado» etiquetadas. El registro solo aparece al ejecutar.
- Mapa de espacio: se abre más grande por defecto (pensado para Full HD).
## 1.6.0
- Las tarjetas ahora forman una **rejilla de 1 a 4 columnas** según el ancho de la ventana (en Full HD caben 3 o 4), con los títulos de grupo en una fila entera. El nombre de cada tarjeta usa todo el ancho; el detalle, la etiqueta y el dato (tamaño, estado) van en la segunda línea. Las ventanas ya convertidas se abren más anchas.
- Las 8 herramientas que faltaban pasan a tarjetas:
- Herramientas de Windows: tarjetas-botón agrupadas con icono; un clic abre la herramienta o hace la acción.
- Claves Wi-Fi: una tarjeta por red; un clic copia su clave. Buscador, contador y «Copiar todas».
- Cambiador de DNS: proveedores como tarjetas (elige uno), con el DNS actual arriba, el servidor en uso preseleccionado y «Más rápido» tras medir la latencia.
- Cambiador de MAC: adaptadores como tarjetas con su MAC, origen (original/modificada) y estado de red; se preselecciona el primero conectado.
- Editor de hosts: cada entrada es una tarjeta con casilla para encenderla o apagarla (sin borrarla), etiqueta «Bloquea el sitio» o «Redirige a…», clic derecho para eliminar, «Bloquear un sitio…» y modo «Editar como texto».
- Cuentas locales: una tarjeta por cuenta con tipo (administrador/estándar), estado y aviso de «sin contraseña».
- Menú del clic derecho: las acciones como tarjetas con dónde aparecen y marca de las ya instaladas.
- Respaldo de datos del cliente: cada carpeta a copiar es una tarjeta con su ruta real y su tamaño; el registro del respaldo solo aparece al respaldar o restaurar.
## 1.5.0
- Tarjetas seleccionables (casilla, icono, nombre, detalle, etiqueta y dato a la derecha) en lugar de listas con casillas, con un resumen grande arriba, para tres herramientas:
- Limpiador de Windows: una tarjeta por categoría con su tamaño real a la derecha y el total que se liberaría arriba. Las opcionales (volcados de memoria) llevan la etiqueta «Opcional».
- Quitar bloatware: las apps con su nombre normal («Noticias», «Solitario», «Xbox»…) en lugar del identificador del paquete, separadas en «Recomendadas para quitar» y «Otras apps».
- Kit post-formateo: cada programa con para qué sirve, etiqueta «Recomendado» y marca «Instalado» (y desmarcado) si ya está en el equipo. El registro de instalación solo aparece al instalar.
## 1.4.0
- Interfaz nueva para las 16 herramientas de «acciones + estado» e «informe» (Ajustes rápidos, Límite de CPU, Sin Suspensión, Reparar red, Defender/UAC/Firewall, Control de Windows Update, Reparar Explorer, Microsoft Store, Restauración y registro, Drivers, Reparador de impresión, Reparar Windows, Informe completo, Licencias, Compatibilidad con Windows 11 y Pantallazos azules).
- El estado y los informes se muestran en tarjetas por sección, con etiquetas de color para lo que está bien (✔), lo que pide atención (!) y lo que está mal (✖), en lugar de texto corrido.
- Los botones de acción ocupan todo el ancho de su columna, se agrupan por tema y crecen a dos líneas si el texto lo necesita; los que piden confirmación lo avisan al pasar el ratón.
- El registro de lo que se hizo va abajo, plegado: se abre solo cuando se ejecuta una acción, y tiene botón «Copiar».
- Ajustes rápidos: botones agrupados (plan de energía, hibernación, suspensión, efectos). Firewall: perfiles en español.
## 1.3.0
- Salud de disco, con interfaz nueva al estilo de Info de hardware: una tarjeta por disco con sello de estado (Bueno / Atención / Malo / Sin datos), veredicto en lenguaje claro y qué hacer.
- Mosaicos con lo que importa: temperatura, vida útil restante del SSD (con barra), tiempo encendido (en horas y en días o años), sectores dañados y veces encendido.
- Barras de espacio libre por unidad (en naranja si pasa del 90 %), resumen arriba («2 discos: 2 bien») y detalles técnicos plegables (serie, firmware, contadores SMART).
- Lectura en segundo plano (la ventana ya no se congela) y «Copiar informe» en texto. El Informe completo del equipo sigue igual.
## 1.2.1
- Programas de inicio: ahora incluye las tareas programadas que arrancan al iniciar sesión o al encender el equipo (sin las de Windows en \Microsoft\). Se pueden encender, apagar o eliminar igual que los demás. Nuevo botón «Programador de tareas».
## 1.2.0
- Programas de inicio, con interfaz nueva de tarjetas: cada programa muestra su icono, su nombre real, el editor y si es para este usuario o para todos, con un interruptor de encendido/apagado en lugar de casillas.
- Contadores arriba (se inician con Windows, desactivados, con problemas) que también filtran al hacer clic, y buscador.
- Avisa en claro de las entradas rotas (el archivo ya no existe) o vacías.
- Menú «•••» por programa: abrir la ubicación del archivo, ver o copiar el comando completo y eliminar del inicio (con confirmación; el programa no se desinstala).
## 1.1.1
- Desinstalar programas: ahora se pueden elegir varios con Ctrl o Mayús y usar «Desinstalar», «Silenciosa», «Forzar borrado» o «Quitar de la lista» sobre todos a la vez.
- En masa: se desinstalan uno tras otro (en silencio si el programa lo permite) y al final sale UNA sola lista de restos con una columna «Programa», con los restos «Seguros» ya marcados por defecto. Los programas que se cancelen, fallen o no tengan desinstalador se saltan y se avisan al final (no se propone borrar algo cuya desinstalación se canceló).
- Lo repetido entre programas se une en una sola fila y lo que cae dentro de otra carpeta o clave no se duplica.
## 1.1.0
- Desinstalar programas, rehecho con un asistente de limpieza: ejecuta el desinstalador del programa y después busca lo que dejó (carpeta de instalación, carpetas de ProgramData/AppData/Menú Inicio, accesos directos, claves de registro, arranque automático, App Paths y servicios) para que elijas qué borrar.
- Solo se marcan por defecto los restos «Seguros» (dentro de la carpeta de instalación o con el nombre exacto del programa); los dudosos salen desmarcados como «Revisar». Nunca se tocan carpetas de Windows ni de Microsoft, y la carpeta del editor solo se borra si queda vacía.
- Antes de borrar, copia de seguridad de las claves de registro en `C:\ProgramData\GigaTech\RespaldoDesinstalar` (archivos .reg para deshacer). Cierra los procesos del programa que sigan abiertos y deja para el próximo reinicio lo que esté en uso.
- Nuevos botones: «Forzar borrado» (limpia sin ejecutar el desinstalador, para programas rotos) y «Quitar de la lista» (solo la entrada).
- Nuevas listas: instalados en los últimos 30 días (resaltados) y actualizaciones, componentes y entradas ocultas.
- No incluye «Instalar y rastrear» de otras herramientas, porque exige un servicio del sistema y la Caja es portable.
## 1.0.8
- Buscador de archivos: se pueden arrastrar los archivos seleccionados al Explorador o al escritorio (copia; con Mayús, mueve y los quita de la lista).

## 1.0.7
- Buscador de archivos: Copiar y Cortar (Ctrl+C / Ctrl+X y menú del clic derecho) hacia el portapapeles de Windows; se pegan con Ctrl+V en el Explorador. Funciona con varios archivos y carpetas.

## 1.0.6
- Buscador de archivos: el selector de tamaño de miniaturas ahora está pegado a la derecha del botón «Miniaturas».

## 1.0.5
- Escáner de LAN: ahora se elige la red de una lista con los rangos de cada adaptador (según su IP y máscara reales, con tu IP y la puerta de enlace), incluye «Todas las redes» y «Personalizado…» para escribir el rango a mano. Marca adaptadores virtuales y redes sin DHCP (169.254). Botón ↻ para releer los adaptadores.

## 1.0.4
- Sin Suspensión: la tarjeta, el subtítulo y el panel de estado explican que es para LDPlayer (vigila dnplayer.exe y dnmultiplayerex.exe).

## 1.0.3
- Respaldo: corregida la detección de la carpeta Descargas cuando está movida a otro disco (el identificador del registro estaba mal).

## 1.0.2
- Respaldo de datos del cliente: ya no depende de `C:\Users`. Detecta los perfiles de todos los discos (registro de Windows + `\Users` de cada disco fijo), permite elegir a mano la carpeta de un usuario («…») y usa la ruta real de Escritorio, Documentos, Descargas, Imágenes, Música, Videos y Favoritos (aunque estén movidas a otro disco u OneDrive).
- «Acerca de»: al hacer clic en la versión (arriba a la derecha) de cualquier ventana.

## 1.0.1
- Sin Suspensión: ahora es una ventana con estado visible, modo manual y control del vigilante de LDPlayer.
- Límite de CPU: textos más cortos y sangría francesa en el panel de estado (los valores largos ya no se desordenan).
- Se muestra la versión en la interfaz.

## 1.0.0
- Estado inicial al comenzar a usar git.
