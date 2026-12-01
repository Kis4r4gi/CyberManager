package com.cybermanager.pagomovilforwarder

import android.app.Activity
import android.app.AlertDialog
import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.widget.Button
import android.widget.EditText
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import org.json.JSONObject

class MainActivity : Activity() {
    private lateinit var prefs: Prefs
    private lateinit var status: TextView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        prefs = Prefs(this)
        setContentView(R.layout.activity_main)

        val server = findViewById<EditText>(R.id.serverUrl)
        val token = findViewById<EditText>(R.id.token)
        val packages = findViewById<EditText>(R.id.packages)
        val keywords = findViewById<EditText>(R.id.keywords)
        val enabled = findViewById<Switch>(R.id.enabled)
        status = findViewById(R.id.status)

        server.setText(prefs.serverUrl)
        token.setText(prefs.token)
        packages.setText(prefs.packages)
        keywords.setText(prefs.keywords)
        enabled.isChecked = prefs.enabled

        findViewById<Button>(R.id.save).setOnClickListener {
            save(server, token, packages, keywords, enabled)
            Toast.makeText(this, "Configuración guardada", Toast.LENGTH_SHORT).show()
            updateStatus()
        }

        findViewById<Button>(R.id.importConfig).setOnClickListener {
            importConfig(server, token)
        }

        findViewById<Button>(R.id.access).setOnClickListener {
            try {
                startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS))
            } catch (ex: ActivityNotFoundException) {
                Toast.makeText(this, "Este móvil no abre la pantalla de acceso", Toast.LENGTH_LONG).show()
            }
        }

        findViewById<Button>(R.id.battery).setOnClickListener {
            try {
                startActivity(
                    Intent(
                        Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                        Uri.parse("package:$packageName")
                    )
                )
            } catch (ex: ActivityNotFoundException) {
                Toast.makeText(this, "Este móvil no permite excluir la batería", Toast.LENGTH_LONG).show()
            }
        }

        findViewById<Button>(R.id.test).setOnClickListener {
            save(server, token, packages, keywords, enabled)
            val sample = "Pago móvil recibido por Bs 250,00. Referencia 778899. " +
                "Teléfono 0424-1234567."
            status.text = "Enviando prueba..."
            ApiClient.send(prefs, sample, "Prueba") { ok, message ->
                runOnUiThread {
                    status.text = if (ok) "Prueba aceptada: $message" else "Error: $message"
                }
            }
        }
    }

    override fun onResume() {
        super.onResume()
        updateStatus()
    }

    private fun save(
        server: EditText,
        token: EditText,
        packages: EditText,
        keywords: EditText,
        enabled: Switch
    ) {
        prefs.serverUrl = ApiClient.normalizeBaseUrl(server.text.toString())
        server.setText(prefs.serverUrl)
        prefs.token = token.text.toString().trim()
        prefs.packages = packages.text.toString()
        prefs.keywords = keywords.text.toString()
        prefs.enabled = enabled.isChecked
    }

    private fun importConfig(server: EditText, token: EditText) {
        val input = EditText(this).apply {
            hint = "Pegue aquí el JSON copiado desde CyberManager"
            minLines = 4
        }
        AlertDialog.Builder(this)
            .setTitle("Importar configuración")
            .setMessage("Copie la configuración desde Pago Móvil > Configuración en la consola y péguela aquí.")
            .setView(input)
            .setPositiveButton("Importar") { _, _ ->
                try {
                    applyImportedConfig(input.text.toString(), server, token)
                } catch (ex: Exception) {
                    Toast.makeText(this, ex.message ?: "No se pudo importar", Toast.LENGTH_LONG).show()
                }
            }
            .setNegativeButton("Cancelar", null)
            .show()
    }

    private fun applyImportedConfig(raw: String, server: EditText, token: EditText) {
        val text = raw.trim()
        if (text.isEmpty()) throw IllegalArgumentException("Pegue la configuración copiada.")
        val json = JSONObject(text)
        val importedToken = json.optString("token").trim()
        if (importedToken.isNotEmpty()) {
            token.setText(importedToken)
            prefs.token = importedToken
        }

        val candidates = mutableListOf<String>()
        json.optString("publicBaseUrl").trim().takeIf { it.isNotEmpty() }?.let { candidates.add(it) }
        json.optString("serverUrl").trim().takeIf { it.isNotEmpty() }?.let { candidates.add(it) }
        val localUrls = json.optJSONArray("localUrls")
        if (localUrls != null) {
            for (i in 0 until localUrls.length()) {
                localUrls.optString(i).trim().takeIf { it.isNotEmpty() }?.let { candidates.add(it) }
            }
        }

        val chosen = candidates.firstOrNull()?.let { ApiClient.normalizeBaseUrl(it) } ?: ""
        if (chosen.isNotEmpty()) {
            server.setText(chosen)
            prefs.serverUrl = chosen
        }

        if (importedToken.isEmpty() && chosen.isEmpty()) {
            throw IllegalArgumentException("La configuración no contiene token ni direcciones del servidor.")
        }

        updateStatus()
        val extra = if (candidates.size > 1)
            "\nSe usó la primera dirección. Puede cambiarla manualmente si necesita otra IP."
        else ""
        Toast.makeText(this, "Configuración importada$extra", Toast.LENGTH_LONG).show()
    }

    private fun updateStatus() {
        val listeners = Settings.Secure.getString(contentResolver, "enabled_notification_listeners")
            ?: ""
        val granted = listeners.split(':').any { it.contains(packageName, ignoreCase = true) }
        val optimized = (getSystemService(POWER_SERVICE) as PowerManager)
            .isIgnoringBatteryOptimizations(packageName)
        status.text = "Acceso a notificaciones: ${if (granted) "sí" else "NO"}\n" +
            "Sin optimización de batería: ${if (optimized) "sí" else "no"}"
    }
}
