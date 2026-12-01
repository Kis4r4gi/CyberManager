package com.cybermanager.pagomovilforwarder

import android.app.Notification
import android.os.Bundle
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import android.util.Log
import java.util.Locale

/**
 * Lee las notificaciones publicadas por los bancos y reenvía el texto al servidor.
 * El usuario debe conceder "Acceso a notificaciones" en Ajustes.
 */
class NotificationForwarderService : NotificationListenerService() {
    private lateinit var prefs: Prefs
    private var lastKey = ""
    private var lastAt = 0L

    override fun onCreate() {
        super.onCreate()
        prefs = Prefs(this)
    }

    override fun onListenerConnected() {
        super.onListenerConnected()
        Log.i(TAG, "Acceso a notificaciones concedido")
    }

    override fun onNotificationPosted(sbn: StatusBarNotification) {
        if (!prefs.enabled) return

        val pkg = sbn.packageName ?: return
        val packages = prefs.packages.split(',')
            .map { it.trim() }
            .filter { it.isNotEmpty() }
        val keywords = prefs.keywords.split(',')
            .map { it.trim().lowercase(Locale.getDefault()) }
            .filter { it.isNotEmpty() }

        // Sin filtros no se envía nada: evita reenviar notificaciones ajenas.
        if (packages.isEmpty() && keywords.isEmpty()) return
        if (packages.isNotEmpty() && packages.none { it.equals(pkg, ignoreCase = true) }) return

        val text = extractText(sbn.notification)
        if (text.isBlank()) return
        val lower = text.lowercase(Locale.getDefault())
        if (keywords.isNotEmpty() && keywords.none { lower.contains(it) }) return

        // Android puede volver a publicar la misma notificación al actualizarla.
        val key = "$pkg|$text"
        val now = System.currentTimeMillis()
        if (key == lastKey && now - lastAt < 10_000) return
        lastKey = key
        lastAt = now

        val sender = bankName(pkg)
        Log.i(TAG, "Reenviando notificación de $sender (${text.length} caracteres)")
        ApiClient.send(prefs, text, sender) { ok, message ->
            Log.i(TAG, "Resultado: ok=$ok, $message")
        }
    }

    private fun extractText(notification: Notification): String {
        val extras: Bundle = notification.extras ?: return ""
        val parts = mutableListOf<String>()

        listOf(
            Notification.EXTRA_TITLE,
            Notification.EXTRA_TITLE_BIG,
            Notification.EXTRA_TEXT,
            Notification.EXTRA_BIG_TEXT,
            Notification.EXTRA_SUMMARY_TEXT
        ).forEach { key ->
            extras.getCharSequence(key)?.toString()?.trim()
                ?.takeIf { it.isNotEmpty() }
                ?.let { parts.add(it) }
        }

        @Suppress("DEPRECATION")
        val messages = extras.getParcelableArray(Notification.EXTRA_MESSAGES)
        messages?.forEach { message ->
            if (message is Bundle) {
                message.getCharSequence("text")?.toString()?.trim()
                    ?.takeIf { it.isNotEmpty() }
                    ?.let { parts.add(it) }
            }
        }

        return parts.distinct().joinToString(" | ").take(4000)
    }

    private fun bankName(packageName: String): String = when {
        packageName.contains("banesco", ignoreCase = true) -> "Banesco"
        packageName.contains("mercantil", ignoreCase = true) -> "Mercantil"
        packageName.contains("bvenezuela", ignoreCase = true) ||
            packageName.contains("bancodevenezuela", ignoreCase = true) -> "Banco de Venezuela"
        packageName.contains("provincial", ignoreCase = true) -> "Provincial"
        packageName.contains("bnc", ignoreCase = true) -> "BNC"
        else -> packageName
    }

    companion object {
        private const val TAG = "CM-PagoMovil"
    }
}
