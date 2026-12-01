package com.cybermanager.pagomovilforwarder

import android.app.Activity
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
        prefs.serverUrl = server.text.toString()
        prefs.token = token.text.toString()
        prefs.packages = packages.text.toString()
        prefs.keywords = keywords.text.toString()
        prefs.enabled = enabled.isChecked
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
