package br.ufpr.lab_mobile.controller

import android.os.Bundle
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import androidx.activity.enableEdgeToEdge
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.getSystemService
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isVisible
import androidx.core.widget.doAfterTextChanged
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.lifecycle.viewModelScope
import br.ufpr.lab_mobile.R
import br.ufpr.lab_mobile.controller.PasswordRecoverySubmission.State
import br.ufpr.lab_mobile.databinding.ActivityPasswordRecoveryBinding
import br.ufpr.lab_mobile.portalApplication
import br.ufpr.lab_mobile.service.LoginService
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

class PasswordRecoveryActivity : AppCompatActivity() {
    private lateinit var binding: ActivityPasswordRecoveryBinding
    private val loginService by lazy { LoginService(portalApplication.loginApi) }
    private val submission by lazy { ViewModelProvider(this)[PasswordRecoverySubmission::class.java] }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        binding = ActivityPasswordRecoveryBinding.inflate(layoutInflater)
        setContentView(binding.root)
        paintSystemBars()

        ViewCompat.setOnApplyWindowInsetsListener(binding.root) { view, insets ->
            val padding = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout() or WindowInsetsCompat.Type.ime(),
            )
            view.setPadding(padding.left, padding.top, padding.right, padding.bottom)
            insets
        }

        if (savedInstanceState == null) binding.email.setText(intent.getStringExtra(EXTRA_EMAIL))
        binding.email.doAfterTextChanged { binding.emailLayout.error = null }
        binding.email.setOnEditorActionListener { _, action, _ ->
            if (action != EditorInfo.IME_ACTION_DONE) return@setOnEditorActionListener false
            submit()
            true
        }
        binding.sendLink.setOnClickListener { submit() }
        binding.backToLogin.setOnClickListener { finish() }

        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                submission.state.collect { render(it) }
            }
        }
    }

    private fun submit() {
        if (!binding.sendLink.isEnabled) return
        binding.errorMessage.isVisible = false
        val email = binding.email.text?.toString().orEmpty().trim()
        val inputError = if (email.length > MAX_EMAIL_LENGTH) {
            R.string.password_recovery_email_too_long
        } else {
            validateEmail(email)?.message
        }
        binding.emailLayout.error = inputError?.let(::getString)
        if (inputError != null) {
            binding.email.requestFocus()
            return
        }

        getSystemService<InputMethodManager>()?.hideSoftInputFromWindow(binding.email.windowToken, 0)
        submission.send(loginService, email)
    }

    private fun render(state: State) {
        val sending = state == State.SENDING
        val sent = state == State.SENT
        binding.form.isVisible = !sent
        binding.email.isEnabled = !sending
        binding.sendLink.isEnabled = !sending && !sent
        binding.sendLink.setText(if (sending) R.string.password_recovery_sending else R.string.password_recovery_send)
        binding.title.setText(if (sent) R.string.password_recovery_sent_title else R.string.password_recovery_title)
        binding.instructions.setText(if (sent) R.string.password_recovery_sent_message else R.string.password_recovery_instructions)
        binding.errorMessage.isVisible = state == State.FAILED
        if (state == State.INVALID_EMAIL) binding.emailLayout.error = getString(R.string.invalid_email)
    }

    companion object {
        internal const val EXTRA_EMAIL = "password_recovery_email"
        private const val MAX_EMAIL_LENGTH = 254
    }
}

/** Mantém o envio e a confirmação durante a recriação da tela. */
internal class PasswordRecoverySubmission : ViewModel() {
    enum class State { READY, SENDING, SENT, INVALID_EMAIL, FAILED }

    private val mutableState = MutableStateFlow(State.READY)
    val state = mutableState.asStateFlow()

    fun send(service: LoginService, email: String) {
        if (state.value == State.SENDING || state.value == State.SENT) return
        mutableState.value = State.SENDING
        viewModelScope.launch {
            mutableState.value = try {
                when (service.requestPasswordRecovery(email)) {
                    202 -> State.SENT
                    400 -> State.INVALID_EMAIL
                    else -> State.FAILED
                }
            } catch (error: CancellationException) {
                throw error
            } catch (_: Exception) {
                State.FAILED
            }
        }
    }
}
