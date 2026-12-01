package com.cybermanager.pagomovilforwarder

import android.content.Context

/** Configuración local de la APK. Nunca guarda credenciales del banco. */
class Prefs(context: Context) {
    private val prefs = context.applicationContext
        .getSharedPreferences("settings", Context.MODE_PRIVATE)

    var serverUrl: String
        get() = prefs.getString(KEY_SERVER, "") ?: ""
        set(value) = prefs.edit().putString(KEY_SERVER, value.trim()).apply()

    var token: String
        get() = prefs.getString(KEY_TOKEN, "") ?: ""
        set(value) = prefs.edit().putString(KEY_TOKEN, value.trim()).apply()

    var packages: String
        get() = prefs.getString(KEY_PACKAGES, "") ?: ""
        set(value) = prefs.edit().putString(KEY_PACKAGES, value.trim()).apply()

    var keywords: String
        get() = prefs.getString(KEY_KEYWORDS, DEFAULT_KEYWORDS) ?: DEFAULT_KEYWORDS
        set(value) = prefs.edit().putString(KEY_KEYWORDS, value.trim()).apply()

    var enabled: Boolean
        get() = prefs.getBoolean(KEY_ENABLED, true)
        set(value) = prefs.edit().putBoolean(KEY_ENABLED, value).apply()

    companion object {
        private const val KEY_SERVER = "serverUrl"
        private const val KEY_TOKEN = "token"
        private const val KEY_PACKAGES = "packages"
        private const val KEY_KEYWORDS = "keywords"
        private const val KEY_ENABLED = "enabled"

        const val DEFAULT_KEYWORDS =
            "pago móvil,pago movil,transferencia,abono,recibido,crédito,credito,referencia"
    }
}
