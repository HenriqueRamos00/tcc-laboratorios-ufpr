package br.ufpr.lab_mobile.service

import br.ufpr.lab_mobile.model.AuthenticatedUser
import br.ufpr.lab_mobile.model.LoginRequest
import br.ufpr.lab_mobile.model.LoginResponse
import br.ufpr.lab_mobile.model.PasswordRecoveryRequest
import java.util.Locale
import retrofit2.Call
import retrofit2.Response
import retrofit2.http.Body
import retrofit2.http.GET
import retrofit2.http.Header
import retrofit2.http.POST

interface LoginApiService {
    @POST("auth/login")
    suspend fun login(@Body request: LoginRequest): Response<LoginResponse>

    @POST("auth/recoveries")
    suspend fun requestPasswordRecovery(@Body request: PasswordRecoveryRequest): Response<Unit>

    @POST("auth/refresh")
    fun refresh(@Header("Authorization") authorization: String): Call<LoginResponse>

    @GET("auth/me")
    fun me(@Header("Authorization") authorization: String): Call<AuthenticatedUser>
}

class LoginService(private val api: LoginApiService) {
    suspend fun login(email: String, password: String) =
        api.login(LoginRequest(normalizeEmail(email), password))

    suspend fun requestPasswordRecovery(email: String): Int {
        val response = api.requestPasswordRecovery(PasswordRecoveryRequest(normalizeEmail(email)))
        response.errorBody()?.close()
        return response.code()
    }

    private fun normalizeEmail(email: String) = email.trim().lowercase(Locale.ROOT)
}
