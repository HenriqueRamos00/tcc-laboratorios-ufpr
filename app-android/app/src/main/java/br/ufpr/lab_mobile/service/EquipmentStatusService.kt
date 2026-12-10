package br.ufpr.lab_mobile.service

import br.ufpr.lab_mobile.model.EquipmentStatus
import br.ufpr.lab_mobile.model.OverallStatus
import com.google.gson.Gson
import com.google.gson.JsonParser
import java.io.IOException
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.channels.trySendBlocking
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.flow
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.sse.EventSource
import okhttp3.sse.EventSourceListener
import okhttp3.sse.EventSources
import retrofit2.HttpException
import retrofit2.Response
import retrofit2.Retrofit
import retrofit2.http.GET
import retrofit2.http.POST
import retrofit2.http.Query

internal data class EquipmentSyncProgress(val running: Boolean, val done: Int, val total: Int)

internal sealed interface EquipmentStatusEvent {
    data object Connected : EquipmentStatusEvent
    data object Disconnected : EquipmentStatusEvent
    data object Reload : EquipmentStatusEvent
    data class Updated(val id: String, val status: EquipmentStatus) : EquipmentStatusEvent
    data class Progress(val value: EquipmentSyncProgress) : EquipmentStatusEvent
    data class Finished(val failed: Boolean) : EquipmentStatusEvent
}

internal class EquipmentStatusUnavailable : IOException("Equipment status is unavailable in this environment")

internal interface EquipmentStatusApiService {
    @GET("api/equipments/status/sync")
    suspend fun progress(): Response<EquipmentSyncProgress>

    @POST("api/equipments/status/sync")
    suspend fun start(): Response<EquipmentSyncProgress>

    @GET("api/equipments/status/counts")
    suspend fun counts(@Query("search") search: String?): Response<Map<String, Int>>
}

internal class EquipmentStatusService(retrofit: Retrofit) {
    private val api = retrofit.create(EquipmentStatusApiService::class.java)
    private val eventSource = EventSources.createFactory(retrofit.callFactory() as OkHttpClient)
    private val eventsUrl = checkNotNull(retrofit.baseUrl().resolve("api/events"))
    private val gson = Gson()
    private var lastEventId: String? = null

    suspend fun progress(): EquipmentSyncProgress = syncProgress(api.progress())

    suspend fun start(): EquipmentSyncProgress = syncProgress(api.start())

    /**
     * As quantidades por situação, contadas pela API sobre a projeção já gravada. A busca vai
     * junto para a contagem seguir o mesmo recorte da listagem.
     */
    suspend fun counts(search: String?): Map<OverallStatus, Int> {
        val response = api.counts(search?.ifBlank { null })
        if (response.code() == 404 || response.code() == 502) throw EquipmentStatusUnavailable()
        val body = successBody(response) ?: throw IOException("Empty equipment status counts response")
        return body.mapNotNull { (code, count) -> OverallStatus.of(code)?.let { it to count } }.toMap()
    }

    fun events(): Flow<EquipmentStatusEvent> = flow {
        var retryDelay = RECONNECT_DELAY_MS
        while (true) {
            try {
                connect().collect { frame ->
                    if (frame.type == null) retryDelay = RECONNECT_DELAY_MS
                    if (frame.id != null) lastEventId = frame.id
                    if (frame.type == "recarregar") lastEventId = null
                    decode(frame)?.let { emit(it) }
                }
            } catch (_: IOException) {
                // Closing the stream and checking progress also handles temporarily unavailable SSE.
            }
            emit(EquipmentStatusEvent.Disconnected)
            delay(retryDelay)
            retryDelay = (retryDelay * 2).coerceAtMost(MAX_RECONNECT_DELAY_MS)
        }
    }

    private fun connect(): Flow<Frame> = callbackFlow {
        val request = Request.Builder().url(eventsUrl)
        lastEventId?.let { request.header("Last-Event-ID", it) }
        val source = eventSource.newEventSource(request.build(), object : EventSourceListener() {
            override fun onOpen(eventSource: EventSource, response: okhttp3.Response) {
                trySendBlocking(Frame(type = null))
            }

            override fun onEvent(eventSource: EventSource, id: String?, type: String?, data: String) {
                trySendBlocking(Frame(type.orEmpty(), id, data))
            }

            override fun onClosed(eventSource: EventSource) { close() }

            override fun onFailure(eventSource: EventSource, t: Throwable?, response: okhttp3.Response?) {
                close(IOException("Equipment status stream closed", t))
            }
        })
        awaitClose(source::cancel)
    }

    private fun decode(frame: Frame): EquipmentStatusEvent? = when (frame.type) {
        null -> EquipmentStatusEvent.Connected
        "recarregar" -> EquipmentStatusEvent.Reload
        "carga.progresso" -> parse<EquipmentSyncProgress>(frame.data)?.let { EquipmentStatusEvent.Progress(it) }
        "carga.concluida" -> parse<FinishedNotice>(frame.data)?.status?.let {
            EquipmentStatusEvent.Finished(failed = it == "failure")
        }
        "equipamento.atualizado" -> parse<EquipmentNotice>(frame.data)?.let { notice ->
            val id = notice.id
            val status = notice.row?.status
            if (!id.isNullOrBlank() && status != null) EquipmentStatusEvent.Updated(id, status) else null
        }
        else -> null
    }

    private inline fun <reified T> parse(data: String): T? =
        runCatching { gson.fromJson(data, T::class.java) }.getOrNull()

    private fun syncProgress(response: Response<EquipmentSyncProgress>): EquipmentSyncProgress {
        if (response.code() == 404) {
            val code = response.errorBody()?.use { body ->
                runCatching { JsonParser.parseString(body.string()).asJsonObject["code"]?.asString }.getOrNull()
            }
            if (code == "equipment-status-unavailable") throw EquipmentStatusUnavailable()
            throw HttpException(response)
        }
        return successBody(response) ?: throw IOException("Empty equipment sync response")
    }

    private data class Frame(val type: String?, val id: String? = null, val data: String = "")
    private data class EquipmentNotice(val id: String?, val row: StatusRow?)
    private data class StatusRow(val status: EquipmentStatus?)
    private data class FinishedNotice(val status: String?)

    private companion object {
        const val RECONNECT_DELAY_MS = 3_000L
        const val MAX_RECONNECT_DELAY_MS = 30_000L
    }
}
