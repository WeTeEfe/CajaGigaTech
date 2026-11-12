# Historial de versiones · Caja de Herramientas GigaTech

La versión se define en `AppInfo.Version` (Program.cs) y se muestra arriba a la derecha de cada ventana.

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
