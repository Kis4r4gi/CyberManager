package com.cybermanager.pagomovilforwarder

import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.time.Instant
import java.util.Locale

/**
 * Envía el texto de la notificación al endpoint anónimo de CyberManager.
 * El token es el del módulo Pago Móvil, nunca una credencial bancaria.
 */
object ApiClient {
    fun send(prefs: Prefs, text: String, sender: String, onResult: (Boolean, String) -> Unit) {
        Thread {
            var connection: HttpURLConnection? = null
            try {
                val base = normalizeBaseUrl(prefs.serverUrl)
                if (base.isEmpty()) {
                    onResult(false, "Falta la URL del servidor")
                    return@Thread
                }

                val url = URL("$base/api/pagos-movil/ingest")
                connection = url.openConnection() as HttpURLConnection
                connection.requestMethod = "POST"
                connection.connectTimeout = 10_000
                connection.readTimeout = 15_000
                connection.setRequestProperty("X-PagoMovil-Token", prefs.token)
                connection.setRequestProperty("Content-Type", "application/json; charset=utf-8")
                connection.doOutput = true

                val payload = JSONObject()
                    .put("text", text)
                    .put("source", "Import")
                    .put("sender", sender)
                    .put("receivedUtc", Instant.now().toString())
                    .toString()

                connection.outputStream.use { it.write(payload.toByteArray(Charsets.UTF_8)) }

                val code = connection.responseCode
                val stream = if (code in 200..299) connection.inputStream else connection.errorStream
                val body = stream?.bufferedReader()?.use { it.readText() }?.take(300) ?: ""
                onResult(code in 200..299, "HTTP $code: $body")
            } catch (ex: Exception) {
                onResult(false, ex.message ?: "Error desconocido al enviar")
            } finally {
                connection?.disconnect()
            }
        }.apply { name = "cybermanager-pago-movil" }.start()
    }

    fun normalizeBaseUrl(raw: String): String {
        var value = raw.trim()
        if (value.isEmpty()) return ""
        if (!value.startsWith("http://", ignoreCase = true) &&
            !value.startsWith("https://", ignoreCase = true)) {
            value = "http://$value"
        }
        value = value.trimEnd('/')
        val ingestSuffix = "/api/pagos-movil/ingest"
        if (value.lowercase(Locale.getDefault()).endsWith(ingestSuffix)) {
            value = value.substring(0, value.length - ingestSuffix.length)
        }
        return value.trimEnd('/')
    }
}
