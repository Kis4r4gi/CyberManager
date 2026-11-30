# Análisis de «zonas WiFi»: CyberPlanet vs. CyberManager

> Fecha: 2026-11-30
> Referencia analizada: `C:\Program Files (x86)\TenaxSoft\CyberPlanet` (CyberPlanet 6.5, TenaxSoft).
> Implementación propia analizada: módulo *Integraciones → Hotspot* de CyberManager 1.4.1 y su
> evolución a zonas en 1.5.0.

Este documento resume qué hace la opción de **zonas WiFi** en CyberPlanet, cómo está construida,
qué tiene hoy CyberManager, las diferencias que importan para vender el servicio y una propuesta
por fases para cerrar la brecha sin copiar dependencias frágiles del software anterior.

---

## 1. Qué es una «zona WiFi» en CyberPlanet

CyberPlanet llama **«Control de zona WiFi»** a un módulo separado del POS, compuesto por:

| Pieza | Archivo / servicio | Función |
| --- | --- | --- |
| Aplicación de administración | `hotspot\HotspotManager.exe` | Ventana «Control de zona WiFi - CyberPlanet»: conexiones establecidas, pendientes e históricas; botones **Bloquear / Activar**; alta de PIN; configuración de la zona. |
| Servicio de red | `hotspot\ServicioMonitor.exe` + `tenaxdrv.sys` + `ndisapi64.dll` | Filtro NDIS y servicio que intercepta el tráfico por MAC, redirige al portal y bloquea/activa equipos. |
| Portal cautivo | `WebServerCP\WebServerCP.exe` | Portal web (ASP.NET) en el puerto **8082**: login de cliente registrado, login por PIN, compra de productos y de tiempo de PC, cambio de contraseña e información de sesión. |
| Base de datos | MySQL `hostpot` (puerto **51897**, usuario `cpHP`) | Configuración de la zona, conexiones, tareas, históricos y lista blanca de puertos. |
| Filtro de contenido | `Squid\bin\squid.exe` + `SrvProxy.ini` | Proxy Squid en `127.0.0.1:3128` con listas de palabras y cabeceras bloqueadas (contenido adulto). |
| Integración con el POS | Base `cyber65` y tablas `tareas_login`, `tareas_login2`, `config_clave_cli`, `tareaswebservercc` | Cola asíncrona mediante la que el hotspot pide al POS validar un cliente, cambiar una clave o aplicar una compra/puntos. |

### 1.1 Una sola zona por instalación

La configuración (`hostpot.configuracion`) es una fila única:

| Campo | Valor observado |
| --- | --- |
| `rango_ip_inicio` / `rango_ip_fin` | `192.168.137.000` – `192.168.137.255` |
| `url_redirect` | `http://192.168.137.1:8082/login.html` |
| `NombreSucursal` | `intergarage` |
| `titulo_login` | `CyberPlanet - Hotspot` |
| `idioma` | `ES` |
| `dias_log` | `30` |
| `horas_reinicio` | `48` |
| `timeout_conexion` | `1` minuto |
| `Picture` | Logo del portal (blob) |

No hay SSID, VLAN ni varias zonas WiFi: **la zona es la LAN del hotspot**. Las tablas
`Zonas`, `Zonas_PCs` y `Zonas_Tarifas` de la base `cyber65` pertenecen a las **zonas de PC del
POS** (tarifas por grupo de equipos), no al módulo WiFi. Es una distinción importante: en
CyberPlanet «zona» significa una cosa en el POS y otra en el hotspot.

### 1.2 Formas de autenticación

`hostpot.configuraciontipousuarios` define los modos y `confighsserver` los habilita:

| Código | Modo | Descripción |
| --- | --- | --- |
| 1 | Cliente registrado | Usuario y contraseña de la cuenta CyberPlanet del cliente. |
| 2 | Ticket / Tarjeta PIN | Código vendido en caja. |
| 3 | Ticket / Tarjeta PIN (variante) | Segunda variante de PIN. |

El portal muestra `login.html` para cliente registrado y `loginpin.html` para PIN. La validación
no la hace el portal: inserta una petición en `tareas_login` / `tareas_login2` y espera que la
consola CyberPlanet responda (`respuesta`: `-1` pendiente, `0` denegado, `1` autorizado, con
`str_respuesta` para mostrar al cliente).

### 1.3 Qué puede hacer el cliente desde el portal

Las cadenas del portal (`WebServerCP.exe`) y las tablas `tareaswebservercc` muestran:

- Ver **tiempo disponible**, tiempo consumido, PC asignada, detalle y crédito.
- **Comprar productos** del catálogo (`Comprar Productos`).
- **Comprar tiempo de PC** desde el teléfono: «Paquete de X minutos / horas de uso de PC»,
  incluido el flujo `creditopasado.html` (pasar crédito a la sesión de PC).
- **Cambiar la contraseña** de la cuenta (`cambiarclave`, `MandartareaClave`, tabla
  `config_clave_cli`).
- Ver **promociones, puntos y ofertas** (`TiempoOfertasPuntos`, `MinutosPC`).
- **Fin de sesión** y cierre desde el propio portal (`infosesion.html`).

Es decir: el portal WiFi de CyberPlanet no es solo un portal de invitados; es una **extensión
móvil de la cuenta del cliente y de la caja**, conectada al mismo saldo, puntos y stock del POS.

### 1.4 Control real de la red

La tabla `hostpot.conexiones` es el corazón del control. Guarda por equipo:

| Grupo | Campos |
| --- | --- |
| Identidad | `mac`, `ip`, `nombre_pc`, `tipo_dispositivo`, `so`, `usuario`, `id_cliente` |
| Sesión | `inicio`, `fin`, `inicio_sesion`, `fin_sesion`, `estado`, `finalizada`, `estado_portal`, `estado_cyberplanet` |
| Consumo | `segundos_consumidos`, `segundos_disponibles`, `gasto`, `credito_inicial` |
| Tráfico | `tx`, `rx`, `bytes_tx`, `bytes_rx`, `tasa_tx`, `tasa_rx` |
| Plan | `perfil_tarifa`, `SesionesSimultaneas`, `sessionid` |
| Operación | `observaciones`, `borrar`, `borro_desde_hpmanager`, `update` |

El ServicioMonitor:

1. Detecta el equipo por MAC/IP dentro del rango configurado.
2. Redirige el HTTP al portal (`url_redirect`).
3. Crea o actualiza la conexión con procedimientos `addConexion` / `modConexion`.
4. Descuenta `segundos_disponibles`, acumula tráfico y tasas.
5. Obedece comandos de la cola `tareas` (`100 = Bloquear`, `101 = Activar`) y `modTarea`.
6. Aplica la **lista blanca de puertos** (`lista_blanca`, 25 reglas: DHCP 67/68, DNS 53,
   MySQL 51897, 8082, etc.), de modo que antes de autenticarse solo pasa lo imprescindible.

El bloqueo es a nivel de driver NDIS, no una marca en base de datos. Por eso el cliente no puede
seguir navegando cuando se le acaba el tiempo.

### 1.5 Filtrado de contenido

`SrvProxy.ini` configura Squid con listas `BadWords` / `BadHeaders` (pornografía, apuestas,
palabras explícitas) y reglas por categoría. El filtro es parte de la zona WiFi: el tráfico del
hotspot sale por el proxy. En CyberManager el filtro equivalente es **NetFiltroWeb** del agente,
que hoy aplica a las PCs, no a los dispositivos WiFi.

### 1.6 Operación y reportes

`HotspotManager.exe` ofrece tres vistas —**Conexiones establecidas**, **Pendientes** e
**Históricas**— con MAC, IP, usuario, tiempo disponible, gasto, estado y acciones de
bloquear/activar. El histórico se conserva `dias_log` días (30 por defecto) y hay vistas SQL
(`view_historicohotspot*`, `vwlistablanca`, `vwtarea`) para reportes.

---

## 2. Flujo completo en CyberPlanet

```
Dispositivo WiFi
   │  DHCP dentro del rango (192.168.137.0/24)
   ▼
ServicioMonitor + tenaxdrv.sys  ──►  redirige HTTP a  http://192.168.137.1:8082/login.html
   │                                      │
   │                                      ▼
   │                              Portal WebServerCP
   │                          (cliente registrado o PIN)
   │                                      │
   │                     inserta tarea en tareas_login / tareas_login2
   │                                      ▼
   │                              Consola CyberPlanet
   │                        valida cuenta / PIN / saldo / puntos
   │                                      │
   │                              respuesta 0/1
   ▼                                      ▼
conexiones (MAC, IP, segundos, tarifa) ◄── autorización
   │
   ├─ descuenta tiempo y tráfico
   ├─ compras y cambio de clave vía tareaswebservercc
   └─ al agotarse: comando 100 (Bloquear) al driver
```

---

## 3. Lo que tiene hoy CyberManager 1.4.1

El módulo vive en **Integraciones → Hotspot** y en el portal `/hotspot`:

| Capacidad | Implementación actual |
| --- | --- |
| Perfiles | `HotspotProfile`: nombre, minutos, límite de velocidad (kbps) y activo. |
| Vouchers | `HotspotVoucher`: código aleatorio hasheado con PBKDF2, últimos 4 dígitos, vigencia, producto opcional, estado y cliente. |
| Sesiones | `HotspotSession`: voucher, cliente, MAC, IP, inicio, fin, estado. |
| Portal | `/hotspot`: canje de código y cuenta regresiva; `POST /api/hotspot/login` y `/logout`. |
| Administración | Endpoints `/api/admin/hotspot/*` con rol `Admin`; pestaña en la consola. |
| Tiempo real | Eventos SignalR `HotspotSessionStarted` / `HotspotSessionEnded`. |
| Activación | `HotspotEnabled = false` por defecto. |
| Expiración | `ExpireDueAsync` marca la sesión como `Expired` al consultar. |

Fortalezas: los códigos nunca se guardan en texto plano, la API de administración está separada
del portal público, el modelo encaja con `Product`/`Customer` y el despliegue no necesita drivers
ni servicios extra.

---

## 4. Comparación directa

| Tema | CyberPlanet | CyberManager 1.4.1 | Brecha |
| --- | --- | --- | --- |
| Zonas | Una zona por instalación (LAN/IP range) | Una sola configuración global | Media |
| SSID / VLAN / varios routers | No | No | Media |
| Login cliente registrado | Sí, contra la cuenta del POS | Solo voucher | **Alta** |
| Login por PIN | Sí | Sí (voucher) | Baja |
| Venta del PIN desde caja | Sí, integrada al POS | Generación manual; no crea venta ni mueve stock | **Alta** |
| Tiempo controlado | Sí, `segundos_disponibles` | Sí, `EndsUtc` | Baja |
| Bloqueo real al agotarse | Sí, driver NDIS | **No**: solo cambia el estado en BD | **Crítica** |
| Límite de velocidad | Por perfil/tarifa | Se guarda, **no se aplica** | **Alta** |
| Consumo de datos | tx/rx, tasas, bytes | No | Alta |
| Límite de dispositivos simultáneos | `SesionesSimultaneas` | Solo una sesión por MAC | Media |
| Redirección al portal | Sí, `url_redirect` | No (el usuario debe abrir `/hotspot`) | **Alta** |
| Lista blanca previa al login | 25 reglas de puertos | No | Media |
| Filtro de contenido WiFi | Squid + listas | NetFiltroWeb solo en PCs | Media |
| Compra de productos/tiempo desde el portal | Sí, contra el POS | No | Alta |
| Puntos y promociones en el portal | Sí | No | Media |
| Cambio de contraseña | Sí | No | Media |
| Histórico y reportes | Conexiones + históricos + vistas | Tabla de sesiones, sin reporte/exportación | Media |
| Dependencias | Driver kernel, MySQL, Squid, WebServerCP, servicio | ASP.NET + SQLite, sin extras | Ventaja propia |
| Credenciales | Texto plano en `.ini` | Configuración del servidor | Ventaja propia |

---

## 5. Diagnóstico: qué falta para que el hotspot sea vendible

1. **No hay control de red.** Hoy un voucher válido abre una sesión en la base, pero el
   dispositivo sigue navegando aunque la sesión expire. El portal es informativo, no restrictivo.
   Es la brecha más importante: sin bloqueo real no se puede cobrar por tiempo con confianza.
2. **No hay venta formal del voucher.** `GenerateVouchersAsync` valida que el producto exista,
   pero no descuenta stock ni crea una venta. El README dice que «controla su stock»; el código
   actual no lo hace. Debe corregirse la expectativa o implementarse.
3. **No hay zona como entidad.** Perfiles y sesiones son globales. Para varios routers, SSID o
   sucursales hace falta `HotspotZone` y credenciales por controlador.
4. **La IP del portal se pierde.** `hotspot.js` envía `ipAddress: null`; el servidor podría tomar
   la IP remota de la conexión HTTP y registrar el equipo de forma más fiable.
5. **El límite de velocidad es decorativo.** Se guarda en el perfil y nunca se aplica.
6. **No hay límite de intentos** en `/api/hotspot/login`; un código de 12 caracteres es fuerte,
   pero conviene limitar por IP/MAC y auditar.
7. **La MAC es declarada por el navegador.** Es falsificable y no sirve como identidad de red; la
   identidad real debe venir del controlador (DHCP lease / RADIUS).

---

## 6. Recomendación por fases

### Fase 0 — Correcciones de honestidad y seguridad (rápida)

- Etiquetar claramente en la consola que el control es **solo de sesión** mientras no haya
  proveedor de red conectado.
- Registrar la IP real desde `HttpContext.Connection.RemoteIpAddress` (y `X-Forwarded-For` si hay
  proxy) en lugar de confiar en el navegador.
- Limitar intentos de login por IP y por MAC; auditar inicios fallidos.
- Al generar vouchers con producto, **descontar stock y registrar la venta** o quitar la promesa
  del README.
- Ocultar el campo de velocidad hasta que se aplique, o rotularlo «se aplicará al conectar el
  controlador».

### Fase A — Control real con un controlador de red (MVP recomendado)

No repetir el driver NDIS de CyberPlanet. Es preferible integrar el hotspot que ya existe en el
router/controlador:

| Opción | Ventaja | Coste |
| --- | --- | --- |
| **MikroTik RouterOS** (API/SSH) | Hotspot nativo, `limit-uptime`, `rate-limit`, `shared-users`, walled-garden, tráfico por usuario. Muy usado en Venezuela. | Bajo |
| **UniFi** (API + portal externo) | Gestión centralizada de APs y portal externo. | Medio |
| **FreeRADIUS / NPS** | Estándar, compatible con Omada, Aruba, Cisco, pfSense. | Medio-alto |
| **pfSense/OPNsense** | Portal cautivo y RADIUS. | Medio |

Diseño propuesto:

- Interfaz `IHotspotNetworkProvider` con implementación `NullHotspotProvider` (actual) y
  `MikroTikHotspotProvider`.
- Al canjear el voucher: crear/actualizar usuario en el router con
  `limit-uptime = minutos`, `rate-limit = velocidad`, `shared-users = 1`, contraseña = código.
- Al cerrar o expirar: deshabilitar/eliminar el usuario y terminar la sesión activa.
- Trabajo en segundo plano cada 30 s: leer sesiones activas y tráfico (`/ip/hotspot/active`),
  actualizar `BytesIn/Out`, `LastSeenUtc` y expirar lo que corresponda.
- Portal: mostrar nombre de zona/logo, cuenta regresiva calculada desde `EndsUtc` del servidor y
  botón **Salir** que primero cierra en el router y luego en la base.

### Fase B — Varias zonas

- Entidad `HotspotZone` (nombre, SSID, rango IP, controlador, credenciales cifradas, portal,
  moneda/tarifas, activo).
- `HotspotProfile.ZoneId` y `HotspotSession.ZoneId`.
- Pestaña **Zonas WiFi** con alta/edición, prueba de conexión y tablero por zona.
- Credenciales del router cifradas con DPAPI/Data Protection, nunca en texto plano.

### Fase C — Integración comercial completa

- Vender el voucher como producto del POS: venta, stock, impresión del código y entrega.
- Login del cliente registrado en el portal reutilizando las credenciales prepagas
  (`Customer` + `PasswordHasher`), sin duplicar cuentas.
- Mostrar saldo, puntos y tiempo restante; permitir recargar o comprar tiempo desde el portal,
  creando una venta pendiente que la caja aprueba (mismo patrón que `StoreOrder`).
- Promociones y puntos en el portal, con el ledger de fidelización existente.

### Fase D — Operación

- Histórico exportable (CSV) por zona, cliente, MAC y rango de fechas.
- Consumo de datos por sesión y por cliente; gráficas de ancho de banda.
- Límite de dispositivos por cliente, lista blanca de MAC y bloqueo manual con efecto real.
- Alertas: router caído, sesión sin tráfico, voucher agotado, intentos de login anómalos.

---

## 7. Modelo de datos sugerido (sin migraciones EF)

Mantener el patrón actual de `EnsureCreatedAsync` + `DbSeeder.EnsureCompatibilityAsync`:

```csharp
HotspotZone {
    int Id; string Name; string? Ssid; string? NetworkRange;
    string? ControllerType; string? ControllerHost; int? ControllerPort;
    string? ControllerSecretCipher; string? PortalTitle; string? PortalLogoPath;
    bool Active; DateTime CreatedUtc;
}

HotspotProfile { + int? ZoneId; }          // null = zona por defecto
HotspotVoucher { + int? SaleId; }          // venta que lo originó
HotspotSession {
    + int? ZoneId; string? DeviceName; string? UserAgent;
    + long BytesIn; long BytesOut; DateTime? LastSeenUtc;
    + HotspotEndReason EndReason;
}
```

Índices recomendados: `HotspotVoucher(Status, ExpiresUtc)`, `HotspotSession(Status, EndsUtc)`,
`HotspotSession(MacAddress, Status)`, `HotspotSession(ZoneId, Status)`.

---

## 8. Criterios de aceptación del MVP

1. Un voucher recién generado permite una sola sesión y un solo dispositivo.
2. Al agotarse el tiempo, el router bloquea el tráfico en menos de 60 s y el portal muestra
   «Sesión finalizada».
3. **Salir** desde el portal corta el acceso en el router, no solo en la base.
4. La velocidad configurada se refleja en una prueba de descarga.
5. El panel muestra IP, MAC, dispositivo, tiempo restante y tráfico real.
6. La sesión sobrevive a un reinicio del servidor (se reconcilia con el router).
7. Vender un voucher en caja descuenta stock, genera factura y el código se imprime una sola vez.
8. Credenciales del router cifradas y nunca visibles en la API.

---

## 9. Qué no conviene copiar de CyberPlanet

- El **driver NDIS** (`tenaxdrv.sys`): frágil, requiere firma, antivirus y permisos de kernel;
  además obliga a mantener un servicio propio en el servidor.
- El **esquema MySQL duplicado** (`hostpot` aparte del POS) y las colas de tareas con sondeo.
- Las **credenciales en texto plano** de `SvrMonitor.ini` y `SrvProxy.ini`.
- El **portal sin control real**: su valor depende del driver; sin él sería igual de informativo
  que el hotspot actual.
- El **Squid** acoplado al servidor: en CyberManager el filtrado ya vive en el agente; para WiFi
  conviene aplicar listas en el router/DNS o en un proxy dedicado.

---

## 10. Evidencia recolectada

- Instalación: `C:\Program Files (x86)\TenaxSoft\CyberPlanet` (fecha 30/11/2026).
- Servicios activos: `MySQLCP65` (MySQL en `0.0.0.0:51897`), `ControldeImpresiones`.
- Base `hostpot`: 18 tablas + 6 vistas; `configuracion` con 1 fila; `lista_blanca` con 25 reglas;
  `conexiones`, `usuarios` e históricos vacíos (instalación sin operación registrada).
- Base `cyber65`: solo `operadores` (instalación incompleta; no había datos de clientes/tarifas
  para contrastar).
- Binarios inspeccionados: `HotspotManager.exe` (300 KB), `ServicioMonitor.exe` (2,1 MB),
  `WebServerCP.exe` (1,3 MB), `tenaxdrv.sys` (56 KB), `squid.exe` (68,8 MB).
- Cadenas y SQL recuperados: `Control de zona WiFi`, `Conexiones establecidas/pendientes/históricas`,
  `addConexion`, `modConexion`, `modTarea`, `segundos_disponibles`, `credito_disponible`,
  `perfil_tarifa`, `SesionesSimultaneas`, `loginPIN`, `infosesion`, `creditopasado`,
  `cambiarclave`, `Comprar Productos`, `Paquete de X minutos/horas de uso de PC`.

---

## 11. Estado de la implementación en CyberManager 1.5.0

La versión 1.5.0 convirtió el hotspot único en **zonas WiFi administrables**:

- **Modelo**: `HotspotZone` y `HotspotFreeTrial` nuevas; `HotspotProfile`, `HotspotVoucher` y
  `HotspotSession` referencian la zona. La zona inicial se siembra en la primera ejecución y la
  migración se hace sin EF Migrations (`CREATE TABLE`/`AddColumnIfMissing` en `DbSeeder`).
- **Administración**: pestaña *Integraciones → Zonas WiFi* con interruptor global, alta/edición
  completa, activar/desactivar, probar controlador y eliminar (bloqueado si hay historial). Los
  perfiles pueden ser globales o de una zona; los vouchers se generan por zona.
- **Portal**: `/hotspot` elige la zona por `zoneId` o selector, aplica marca, aviso, logo, idioma y
  términos por zona, y ofrece voucher, cuenta de cliente y **prueba gratuita**. El estado de la
  sesión se consulta cada 5 s para actualizar contador y consumo.
- **Prueba gratuita**: una vez por dispositivo y zona (clave `MAC > IP > huella del navegador`),
  entre 10 y 30 minutos; el segundo intento responde `409`. El registro queda en
  `HotspotFreeTrials` con IP, MAC y sesión asociada.
- **Sesiones**: límites por zona (simultáneas, equipos por cliente, MAC bloqueadas), cierre al
  desactivar la zona o el módulo, expiración periódica cada 30 s y sincronización de tráfico con el
  controlador.
- **Controlador**: `MikroTikHotspotProvider` por API REST (RouterOS 7) crea usuarios hotspot con
  `limit-uptime`/`rate-limit`, los revoca al terminar y reconcilia sesiones. La contraseña se cifra
  con Data Protection y nunca se devuelve por la API. `SessionOnlyHotspotProvider` sigue siendo el
  modo por defecto y avisa con honestidad que no corta el tráfico.
- **Pendiente de validación real**: probar el proveedor MikroTik contra un router accesible
  (creación/revocación/velocidad y reconciliación tras reinicio) y el flujo completo del portal
  con dispositivos reales. La venta de vouchers desde el POS y el descuento de stock siguen fuera
  del alcance de esta versión.
