package br.ufpr.lab_mobile.controller

import android.app.Activity
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.updateLayoutParams
import br.ufpr.lab_mobile.R

/**
 * Pinta as faixas das barras do sistema e declara o contraste dos ícones.
 *
 * Com `targetSdk` 35 ou mais o sistema deixa de pintar a barra de status, e a janela passa a
 * desenhar por baixo dela, então `android:statusBarColor` não tem efeito. A faixa vira área do
 * aplicativo, e quem a desenha é ele. A barra de navegação segue a mesma regra no modo gestos;
 * no modo de três botões a cor do tema ainda valeria, e é dela que vem o véu cinza sobre branco.
 *
 * Por isso as duas faixas são desenhadas aqui, com altura vinda dos insets, em vez de pedidas ao
 * tema: o resultado passa a ser o mesmo em qualquer modo de navegação e em qualquer versão.
 *
 * `isAppearanceLightStatusBars` segue a convenção invertida da plataforma: `false` quer dizer
 * fundo escuro, e portanto ícone claro.
 */
fun Activity.paintSystemBars() {
    val content = findViewById<FrameLayout>(android.R.id.content)
    val controller = WindowCompat.getInsetsController(window, window.decorView)
    controller.isAppearanceLightStatusBars = false
    controller.isAppearanceLightNavigationBars = false

    val statusStrip = stripOf(R.color.lactec_nav, Gravity.TOP, content)
    val navigationStrip = stripOf(R.color.lactec_dock, Gravity.BOTTOM, content)

    ViewCompat.setOnApplyWindowInsetsListener(content) { _, insets ->
        val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
        statusStrip.updateLayoutParams { height = bars.top }
        navigationStrip.updateLayoutParams { height = bars.bottom }
        insets
    }
}

/** A faixa nasce com altura zero e só cresce quando os insets chegam. */
private fun Activity.stripOf(colorId: Int, gravity: Int, content: ViewGroup): View {
    val strip = View(this)
    strip.setBackgroundColor(ContextCompat.getColor(this, colorId))
    content.addView(strip, FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, 0, gravity))
    return strip
}
