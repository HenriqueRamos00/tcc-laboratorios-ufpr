package br.ufpr.lab_mobile.service

import br.ufpr.lab_mobile.model.Equipment
import br.ufpr.lab_mobile.model.EquipmentDetail
import br.ufpr.lab_mobile.model.EquipmentReport
import br.ufpr.lab_mobile.model.EquipmentStatus
import br.ufpr.lab_mobile.model.OverallStatus
import br.ufpr.lab_mobile.model.filterEquipment
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.runBlocking
import okhttp3.Interceptor
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.ResponseBody
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.Assert.*
import org.junit.Test
import retrofit2.HttpException
import retrofit2.Response
import retrofit2.Retrofit
import retrofit2.converter.gson.GsonConverterFactory
import java.io.IOException

class EquipmentServiceTest {
    @Test
    fun `maps controller array nullable fields and ignores unused fields through the portal route`() = runBlocking {
        val service = service("""[
            {"id":"opaque-1","serialNumber":"SN-17","tag":"TR-A","type":null,"location":null,
             "equipmentTag":"TR-PLACA","company":"Empresa","identification":"unused","reportCount":3,"mostRecentReportDate":"2026-10-12"},
            {"id":"opaque-2","serialNumber":null,"tag":"TR-B","type":"Transformador","location":"Local",
             "status":{"overall":"alerta","chromatography":{"conformity":"alerta","resultLabel":null},
               "physicalChemical":null,"lastReportDate":"2026-10-12","updatedAt":"2026-12-01T10:00:00Z","sortKey":"k"}},
            {"id":"opaque-3","tag":"TR-C","status":null}
        ]""") { request ->
            assertEquals("/api/equipments", request.url.encodedPath)
            assertEquals("page=1&pageSize=20", request.url.query)
            assertEquals("GET", request.method)
        }
        val equipment = service.allEquipment()
        assertEquals(3, equipment.size)
        assertEquals(Equipment("opaque-1", "SN-17", "TR-A", null, null, "TR-PLACA"), equipment[0])
        assertEquals(
            Equipment("opaque-2", null, "TR-B", "Transformador", "Local", status = EquipmentStatus("alerta")),
            equipment[1],
        )
        assertEquals(OverallStatus.ALERT, equipment[1].overallStatus)
        assertEquals(Equipment("opaque-3", null, "TR-C", null, null), equipment[2])
        assertNull("absent and null situation are the same", equipment[0].overallStatus)
    }

    @Test
    fun `walks every page until the total informed by the API`() = runBlocking {
        val pages = mutableListOf<String?>()
        val service = service({ request ->
            val page = request.url.queryParameter("page")!!
            pages += page
            val first = (page.toInt() - 1) * 20 + 1
            (first..minOf(first + 19, 45)).joinToString(",", "[", "]") { """{"id":"e-$it"}""" }
        }, total = 45)
        assertEquals((1..45).map { "e-$it" }, service.allEquipment().map(Equipment::id))
        assertEquals(listOf("1", "2", "3"), pages)
    }

    @Test
    fun `a failing page is reported and keeps the equipment that already arrived`() = runBlocking {
        var failing = true
        val api = object : FakeEquipmentApi() {
            override suspend fun getEquipment(page: Int, pageSize: Int, search: String?, status: String?): Response<List<Equipment>> =
                if (page > 1 && failing) Response.error(502, "{}".toResponseBody())
                else Response.success(List(pageSize) { Equipment("e-$it", null, null, null, null) },
                    okhttp3.Headers.headersOf("X-Total-Count", "30"))
        }
        val equipment = EquipmentService(api).equipment()
        try {
            equipment.loadRemaining()
            fail("Expected HTTP 502")
        } catch (error: HttpException) {
            assertEquals(502, error.code())
        }
        assertEquals(20, equipment.items.size)
        assertFalse(equipment.isComplete)
        failing = false
        equipment.loadRemaining()
        assertTrue(equipment.isComplete)
    }

    @Test
    fun `empty array stays empty`() = runBlocking {
        assertTrue(service("[]").allEquipment().isEmpty())
    }

    @Test
    fun `HTTP errors remain errors instead of an empty list`() = runBlocking {
        listOf(401, 403, 404, 500, 502, 503).forEach { code ->
            try {
                service("{}", code = code).allEquipment()
                fail("Expected HTTP $code")
            } catch (error: HttpException) {
                assertEquals(code, error.code())
            }
        }
    }

    @Test
    fun `missing or malformed response is a loading failure`() = runBlocking {
        listOf("null", "{}", "not json").forEach { body ->
            try {
                service(body).allEquipment()
                fail("Expected invalid-body failure")
            } catch (error: Exception) {
                assertFalse(error is HttpException)
            }
        }
    }

    @Test
    fun `network failure and cancellation are preserved`() = runBlocking {
        listOf(IOException("Offline"), CancellationException("Cancelled")).forEach { failure ->
            val api = object : FakeEquipmentApi() {
                override suspend fun getEquipment(page: Int, pageSize: Int, search: String?, status: String?): Response<List<Equipment>> = throw failure
            }
            try {
                EquipmentService(api).allEquipment()
                fail("Expected original failure")
            } catch (error: Exception) {
                assertSame(failure, error)
            }
        }
    }

    @Test
    fun `trimmed serial and TAG substrings ignore case and preserve server order`() {
        val items = listOf(
            Equipment("1", "SN-123", "other", "matching", "matching"),
            Equipment("2", null, "tag-123", null, null),
            Equipment("3", "serial", null, null, null),
        )
        assertEquals(listOf(items[0], items[1]), filterEquipment(items, " 123 "))
        assertEquals(listOf(items[0]), filterEquipment(items, " sn- "))
        assertEquals(listOf(items[1]), filterEquipment(items, " TAG- "))
        assertTrue(filterEquipment(items, "matching").isEmpty())
        assertTrue(filterEquipment(items, "unknown").isEmpty())
        val registered = Equipment("4", "SN-900", "SN-900", null, null, "TR-PLACA")
        assertEquals("nameplate TAG", listOf(registered), filterEquipment(items + registered, "tr-placa"))
        listOf("", "  ", "\t\n").forEach { assertSame(items, filterEquipment(items, it)) }
        assertTrue(filterEquipment(emptyList(), "123").isEmpty())
    }

    private suspend fun EquipmentService.allEquipment() = equipment().apply { loadRemaining() }.items

    private fun service(body: String, code: Int = 200, check: (okhttp3.Request) -> Unit = {}): EquipmentService =
        service({ request -> check(request); body }, code)

    private fun service(respond: (okhttp3.Request) -> String, code: Int = 200, total: Int? = null): EquipmentService {
        val client = OkHttpClient.Builder().addInterceptor(Interceptor { chain ->
            val body = respond(chain.request())
            okhttp3.Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1)
                .code(code).message("Test response")
                .apply { total?.let { header("X-Total-Count", it.toString()) } }
                .body(body.toResponseBody()).build()
        }).build()
        val api = Retrofit.Builder().baseUrl("http://localhost/").client(client)
            .addConverterFactory(GsonConverterFactory.create()).build().create(EquipmentApiService::class.java)
        return EquipmentService(api)
    }

    private open class FakeEquipmentApi : EquipmentApiService {
        override suspend fun getEquipment(page: Int, pageSize: Int, search: String?, status: String?): Response<List<Equipment>> = throw NotImplementedError()
        override suspend fun getEquipmentDetail(id: String): Response<EquipmentDetail> = throw NotImplementedError()
        override suspend fun getEquipmentReports(id: String, page: Int, pageSize: Int): Response<List<EquipmentReport>> =
            throw NotImplementedError()
        override suspend fun getReportDocument(id: String, reportId: String): Response<ResponseBody> = throw NotImplementedError()
    }
}
