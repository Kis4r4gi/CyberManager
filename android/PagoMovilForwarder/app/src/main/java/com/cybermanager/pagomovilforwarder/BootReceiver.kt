package com.cybermanager.pagomovilforwarder

import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.service.notification.NotificationListenerService

/** Vuelve a enlazar el lector de notificaciones después de reiniciar el móvil. */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED) return
        NotificationListenerService.requestRebind(
            ComponentName(context, NotificationForwarderService::class.java)
        )
    }
}
