# Pago Móvil Forwarder (APK privada)

APK de Android que lee las **notificaciones** de las apps bancarias y reenvía su texto a
CyberManager. El servidor ya contiene el parser y la conciliación de Pago Móvil, así que la APK solo
copia y envía; no guarda credenciales del banco ni abre su app.

## Requisitos

- Android 8.0 (API 26) o superior.
- Para compilar: **JDK 17** y **Android SDK Platform 35** (Android Studio o `cmdline-tools`).
- El servidor de CyberManager debe ser alcanzable desde el WiFi del móvil. Por defecto escucha en
  el puerto `5080`; use la IP de la PC, no `localhost`.

## Compilación

En este equipo las herramientas ya están descargadas en `C:\CyberBuildTools`
(JDK 17 Temurin, Android SDK Platform 35, Build-Tools 35.0.0 y platform-tools). Para recompilar:

```powershell
.\compilar.ps1
```

El script fija `JAVA_HOME`/`ANDROID_HOME`, genera `local.properties`, ejecuta Gradle y copia la APK
a `artifacts\CyberManager-PagoMovilForwarder-1.0.0.apk`. Si las herramientas están en otra ruta,
ajuste las variables `$jdk` y `$sdk` al inicio del script.

La APK compilada queda en `artifacts\CyberManager-PagoMovilForwarder-1.1.0.apk` y también en:

```text
app\build\outputs\apk\debug\app-debug.apk
```

SHA-256 de la APK 1.1.0: `7B3C5EF48B4C841FBA91FC86C5AE586243496E69EFE77C330C459C0EC7DFB2F6`.
Está firmada con el certificado de depuración de Android (válido para uso interno); para distribuirla
a terceros conviene generar un keystore propio y firmar un build `release`.

Para instalarlo por cable con `adb`:

```powershell
adb install -r app\build\outputs\apk\debug\app-debug.apk
```

También puede copiar el APK al móvil y abrirlo directamente (hay que permitir *instalar apps
desconocidas*).

## Configuración en el móvil

### Forma fácil (recomendada)

1. En la consola de CyberManager (Admin), abra *Pago Móvil → Configuración*.
2. Copie el campo **“Configuración para la APK”** (es un JSON con token, IPs locales y URL pública opcional).
3. En la APK, toque **Importar configuración** y pegue el JSON.
4. Toque **Guardar**.

La APK usará la primera dirección disponible. Si el servidor tiene varias IPs o una dirección pública,
puede cambiar manualmente la URL antes de guardar.

### Forma manual

1. Abra la app y llene:
   - **URL del servidor**: `http://192.168.1.10:5080` (ajuste la IP mostrada en la consola).
   - **Token de ingesta**: el generado en *Pago Móvil → Configuración* de la consola (solo Admin).
   - **Paquetes de banca**: opcional. Si los deja vacíos, se revisan todas las notificaciones que
     contengan las palabras clave. Para limitar, ponga los nombres de paquete separados por coma.
   - **Palabras clave**: por defecto `pago móvil,pago movil,transferencia,abono,recibido,crédito,credito,referencia`.
2. Toque **Guardar**.

Después de configurar:

3. Toque **Activar acceso a notificaciones** y active la app en los ajustes de Android.
4. Toque **Ignorar optimizaciones de batería** si el fabricante cierra servicios en segundo plano.
5. Toque **Probar envío**: debe responder `Prueba aceptada` y aparecer un crédito en
   *Pago Móvil → Créditos* (sin coincidencia, porque es texto de prueba).

Para saber el paquete de una app bancaria, con el móvil conectado ejecute:

```powershell
adb shell dumpsys activity activities | Select-String "mResumedActivity"
```

## Cómo funciona

- `NotificationListenerService` recibe cada notificación publicada.
- Filtra por paquete y por palabras clave; evita reenviar dos veces la misma notificación en 10 s.
- Extrae título, texto, texto grande y mensajes de estilo messaging.
- Envía:

```http
POST http://<servidor>:5080/api/pagos-movil/ingest
X-PagoMovil-Token: <token>
Content-Type: application/json

{
  "text": "<texto de la notificación>",
  "source": "Import",
  "sender": "Banesco",
  "receivedUtc": "2026-11-30T18:30:00Z"
}
```

- CyberManager parsea monto, referencia, teléfono y banco, aplica la conciliación configurada y
  descarta duplicados por referencia.

## Límites

- Si el banco no muestra monto y referencia en la notificación, no se puede verificar
  automáticamente: hace falta el SMS/correo o pegar el aviso en la consola.
- Si el banco envía SMS, un receptor SMS es más estable; se puede agregar como respaldo.
- El permiso de acceso a notificaciones es sensible. Esta APK se distribuye directamente para uso
  interno; publicarla en Google Play requiere declaración y puede ser rechazada.
- La app no funciona si el usuario desactiva las notificaciones del banco o no concede el acceso.
- El token viaja en la cabecera. Para usar la APK fuera de la LAN, publique el servidor con HTTPS o
  VPN; no deje `http` abierto a Internet.
