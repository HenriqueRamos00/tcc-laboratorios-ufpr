package br.ufpr.lab_mobile.service

import br.ufpr.lab_mobile.controller.EquipmentStatusSync
import br.ufpr.lab_mobile.controller.EquipmentStatusSyncState
import br.ufpr.lab_mobile.model.EquipmentStatus
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.take
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.asResponseBody
import okhttp3.ResponseBody.Companion.toResponseBody
import okio.Pipe
import okio.buffer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import retrofit2.HttpException

class EquipmentStatusServiceTest {
    @Test
    fun `consulta o progresso e solicita a atualizacao geral sem corpo`() = runBlocking {
        val methods = mutableListOf<String>()
        val service = service { request ->
            assertEquals("/portal/api/equipments/status/sync", request.url.encodedPath)
            methods += request.method
            if (request.method == "POST") {
                assertEquals(0L, request.body?.contentLength())
                respond(request, 202, """{"running":true,"done":0,"total":3}""")
            } else {
                respond(request, 200, """{"running":false,"done":0,"total":0}""")
            }
        }

        assertEquals(EquipmentSyncProgress(false, 0, 0), service.progress())
        assertEquals(EquipmentSyncProgress(true, 0, 3), service.start())
        assertEquals(listOf("GET", "POST"), methods)
    }

    @Test
    fun `distingue ambiente sem suporte de um erro HTTP comum`() = runBlocking {
        val unsupported = service { respond(it, 404, """{"code":"equipment-status-unavailable"}""") }
        val notFound = service { respond(it, 404, """{"code":"not-found"}""") }

        assertTrue(runCatching { unsupported.progress() }.exceptionOrNull() is EquipmentStatusUnavailable)
        assertTrue(runCatching { notFound.start() }.exceptionOrNull() is HttpException)
    }

    @Test
    fun `le situacoes e progresso pelo SSE e retoma do ultimo evento`() = runBlocking {
        val resumeHeaders = mutableListOf<String?>()
        val service = service { request ->
            assertEquals("/portal/api/events", request.url.encodedPath)
            assertEquals("text/event-stream", request.header("Accept"))
            resumeHeaders += request.header("Last-Event-ID")
            val stream = if (resumeHeaders.size == 1) """
                event: ping
                data:

                id: 41
                event: equipamento.atualizado
                data: {"id":"eq-1","row":{"status":{"overall":"alerta"}},"failed":false}

                id: 42
                event: carga.progresso
                data: {"running":true,"done":1,"total":2}
            """ else """
                id: 43
                event: carga.concluida
                data: {"status":"failure"}
            """
            respond(request, 200, stream.trimIndent() + "\n\n", "text/event-stream")
        }

        val events = withTimeout(10_000) { service.events().take(6).toList() }
        assertEquals(listOf(
            EquipmentStatusEvent.Connected,
            EquipmentStatusEvent.Updated("eq-1", EquipmentStatus("alerta")),
            EquipmentStatusEvent.Progress(EquipmentSyncProgress(true, 1, 2)),
            EquipmentStatusEvent.Disconnected,
            EquipmentStatusEvent.Connected,
            EquipmentStatusEvent.Finished(failed = true),
        ), events)
        assertNull(resumeHeaders.first())
        assertEquals("42", resumeHeaders.last())
    }

    @Test
    fun `resposta atrasada do POST nao reabre uma carga concluida pelo SSE`() = runBlocking {
        val pipe = Pipe(4096)
        val postPending = CompletableDeferred<Unit>()
        val releasePost = CountDownLatch(1)
        val reloaded = CompletableDeferred<Unit>()
        val state = MutableStateFlow(EquipmentStatusSyncState())
        val service = service { request ->
            when {
                request.url.encodedPath.endsWith("/events") -> Response.Builder().request(request)
                    .protocol(Protocol.HTTP_1_1).code(200).message("Test events")
                    .body(pipe.source.buffer().asResponseBody("text/event-stream".toMediaType())).build()
                request.method == "POST" -> {
                    postPending.complete(Unit)
                    check(releasePost.await(10, TimeUnit.SECONDS))
                    respond(request, 202, """{"running":true,"done":0,"total":1}""")
                }
                else -> respond(request, 200, """{"running":false,"done":0,"total":0}""")
            }
        }
        val sync = EquipmentStatusSync(service, { state.value = it }, { _, _ -> }, { reloaded.complete(Unit) })
        val observer = launch { sync.observe() }

        try {
            withTimeout(10_000) {
                state.first { it.available }
                val sending = launch { sync.start() }
                postPending.await()
                pipe.sink.buffer().writeUtf8("id: 1\nevent: carga.concluida\ndata: {\"status\":\"success\"}\n\n").flush()
                reloaded.await()
                releasePost.countDown()
                sending.join()
                assertEquals(EquipmentStatusSyncState(available = true), state.value)
            }
        } finally {
            releasePost.countDown()
            observer.cancelAndJoin()
            pipe.sink.close()
        }
    }

    private fun service(respond: (Request) -> Response): EquipmentStatusService {
        val client = OkHttpClient.Builder().addInterceptor { chain -> respond(chain.request()) }.build()
        val retrofit = RetrofitProvider.publicRetrofit("https://example.test/portal/").newBuilder()
            .client(client).build()
        return EquipmentStatusService(retrofit)
    }

    private fun respond(request: Request, code: Int, body: String, media: String = "application/json"): Response =
        Response.Builder().request(request).protocol(Protocol.HTTP_1_1)
            .code(code).message("Test response").body(body.toResponseBody(media.toMediaType())).build()
}
