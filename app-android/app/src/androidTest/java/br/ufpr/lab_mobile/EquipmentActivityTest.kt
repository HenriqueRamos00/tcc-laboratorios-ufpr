package br.ufpr.lab_mobile

import android.app.Activity
import android.app.Instrumentation
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Rect
import android.os.SystemClock
import android.view.Gravity
import android.view.View
import android.view.inputmethod.InputMethodManager
import android.widget.EditText
import android.widget.TextView
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.drawerlayout.widget.DrawerLayout
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.runner.lifecycle.ActivityLifecycleMonitorRegistry
import androidx.test.runner.lifecycle.Stage
import br.ufpr.lab_mobile.controller.EquipmentActivity
import br.ufpr.lab_mobile.controller.EquipmentDetailsActivity
import br.ufpr.lab_mobile.controller.LoginActivity
import br.ufpr.lab_mobile.model.Equipment
import br.ufpr.lab_mobile.model.OverallStatus
import br.ufpr.lab_mobile.model.countByStatus
import br.ufpr.lab_mobile.model.filterByStatus
import br.ufpr.lab_mobile.model.filterEquipment
import br.ufpr.lab_mobile.service.RetrofitProvider
import com.google.gson.Gson
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import java.io.File
import java.io.IOException
import java.util.concurrent.ConcurrentLinkedQueue
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.asResponseBody
import okhttp3.ResponseBody.Companion.toResponseBody
import okio.Pipe
import okio.buffer
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class EquipmentActivityTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val context = instrumentation.targetContext
    private val gson = Gson()
    private val retrofitField = RetrofitProvider::class.java.getDeclaredField("retrofit").apply { isAccessible = true }
    private val baseUrlField = RetrofitProvider::class.java.getDeclaredField("currentBaseUrl").apply { isAccessible = true }
    private var oldRetrofit: Any? = null
    private var oldBaseUrl: Any? = null
    private var scenario: ActivityScenario<EquipmentActivity>? = null
    private val requests = ConcurrentLinkedQueue<Request>()
    private val syncPosts = AtomicInteger()
    @Volatile private var syncProgress = SYNC_IDLE
    @Volatile private var statusEvents: Pipe? = null
    @Volatile private var body = FIXTURE
    @Volatile private var status = 200
    @Volatile private var offline = false
    @Volatile private var responseGate: CountDownLatch? = null
    /** Total de equipamentos numerados servidos em páginas; `null` responde sempre [body]. */
    @Volatile private var numberedTotal: Int? = null
    /** Página em que a API passa a falhar. */
    @Volatile private var failingPage: Int? = null
    /** Página que espera o portão aberto. */
    @Volatile private var gatedPage: Int? = null

    @Before
    fun installResponses() {
        TestSession.clear(context)
        oldRetrofit = retrofitField.get(null)
        oldBaseUrl = baseUrlField.get(null)
        val client = OkHttpClient.Builder().addInterceptor(TestSession.interceptor(context)).addInterceptor { chain ->
            val request = chain.request()
            val response = Response.Builder().request(request).protocol(Protocol.HTTP_1_1).message("Instrumented response")
            val events = statusEvents
            when (request.url.encodedPath) {
                "/api/equipments/status/sync" -> {
                    if (events == null) return@addInterceptor response.code(404)
                        .body("""{"code":"equipment-status-unavailable"}""".toResponseBody()).build()
                    if (request.method == "POST") {
                        syncPosts.incrementAndGet()
                        syncProgress = """{"running":true,"done":0,"total":2}"""
                        return@addInterceptor response.code(202).body(syncProgress.toResponseBody()).build()
                    }
                    return@addInterceptor response.code(200).body(syncProgress.toResponseBody()).build()
                }
                "/api/equipments/status/counts" -> {
                    val rows = equipmentFixture()
                    if (events == null && rows.none { it.overallStatus != null }) {
                        return@addInterceptor response.code(404)
                            .body("""{"code":"equipment-status-unavailable"}""".toResponseBody()).build()
                    }
                    val matching = filterEquipment(rows, request.url.queryParameter("search").orEmpty())
                    val counts = countByStatus(matching).mapKeys { it.key.code }
                    return@addInterceptor response.code(200).body(gson.toJson(counts).toResponseBody()).build()
                }
                "/api/events" -> {
                    checkNotNull(events)
                    return@addInterceptor response.code(200)
                        .body(events.source.buffer().asResponseBody("text/event-stream".toMediaType())).build()
                }
            }
            requests.add(request)
            val page = request.url.queryParameter("page")!!.toInt()
            if (gatedPage == null || gatedPage == page) responseGate?.await(10, TimeUnit.SECONDS)
            if (offline || (failingPage != null && page == failingPage)) throw IOException("Offline test")
            val pageSize = request.url.queryParameter("pageSize")!!.toInt()
            val searched = filterEquipment(equipmentFixture(), request.url.queryParameter("search").orEmpty())
            val matching = filterByStatus(searched, OverallStatus.of(request.url.queryParameter("status")))
            val items = matching.drop((page - 1) * pageSize).take(pageSize)
            response.code(status).header("X-Total-Count", matching.size.toString())
                .body(gson.toJson(items).toResponseBody()).build()
        }.build()
        retrofitField.set(null, RetrofitProvider.retrofit(context.getString(R.string.api_base_url)).newBuilder().client(client).build())
    }

    private fun equipmentFixture(): List<Equipment> = numberedTotal?.let { total ->
        (1..total).map { Equipment(it.toString(), "SN-$it", "TR-$it", null, null) }
    } ?: gson.fromJson(body, Array<Equipment>::class.java).toList()

    @After
    fun restore() {
        responseGate?.countDown()
        scenario?.close()
        statusEvents?.sink?.close()
        retrofitField.set(null, oldRetrofit)
        baseUrlField.set(null, oldBaseUrl)
        TestSession.clear(context)
    }

    @Test
    fun syncShowsProgressUpdatesCardsAndReloadsOnCompletion() {
        val pipe = Pipe(4096)
        statusEvents = pipe
        body = (1..25).joinToString(prefix = "[", postfix = "]") { """{"id":"e$it","tag":"TR-$it","status":null}""" }
        launch()
        awaitItems(20, hasMore = true)
        await("sync is available") { check { activity ->
            activity.findViewById<View>(R.id.syncEquipment).let { it.isShown && it.isEnabled }
        } }
        onActivity { activity ->
            activity.findViewById<View>(R.id.syncEquipment).performClick()
            activity.findViewById<View>(R.id.syncEquipment).performClick()
        }
        await("server progress appears") { check { activity ->
            text(activity.findViewById(R.id.equipmentList), R.id.syncEquipment) == "Atualizando… 0 de 2"
        } }
        assertEquals(1, syncPosts.get())

        val events = pipe.sink.buffer()
        events.writeUtf8("id: 1\nevent: equipamento.atualizado\ndata: {\"id\":\"e1\",\"row\":{\"status\":{\"overall\":\"alerta\"}}}\n\n")
        events.writeUtf8("id: 2\nevent: carga.progresso\ndata: {\"running\":true,\"done\":1,\"total\":2}\n\n")
        events.flush()
        await("card and progress show the update before reloading") { check { activity ->
            val view = list(activity).findViewHolderForAdapterPosition(1)?.itemView
            view?.findViewById<TextView>(R.id.status)?.text == "Alerta" &&
                activity.findViewById<TextView>(R.id.syncEquipment).text == "Atualizando… 1 de 2"
        } }
        assertEquals(1, requests.size)

        body = body.replaceFirst("\"status\":null", "\"status\":{\"overall\":\"alerta\"}")
        syncProgress = SYNC_IDLE
        events.writeUtf8("id: 3\nevent: carga.concluida\ndata: {\"status\":\"success\"}\n\n").flush()
        await("completion reloads the list and enables the button") { requests.size == 2 && check {
            it.findViewById<View>(R.id.syncEquipment).isEnabled &&
                it.findViewById<Chip>(R.id.statusAlert)?.text == "Alerta (1)"
        } }
        awaitItems(20, hasMore = true)
        assertEquals(listOf("1", "1"), requestedPages())
    }

    @Test
    fun loadingContentPlaceholdersServerSearchAndDetailsNavigation() {
        responseGate = CountDownLatch(1)
        launch()
        await("loading visible") { check { it.findViewById<View>(R.id.loading)?.visibility == View.VISIBLE } }
        responseGate!!.countDown()
        awaitItems(3)
        assertEquals("Bearer ${context.portalApplication.sessions.current!!.token}", requests.single().header("Authorization"))
        assertEquals("/api/equipments", requests.single().url.encodedPath)
        val opened = OpenedDetails()
        instrumentation.addMonitor(opened)
        onActivity { activity ->
            val card = list(activity).findViewHolderForAdapterPosition(1)!!.itemView
            assertEquals("SN-17", card.findViewById<TextView>(R.id.serialNumber).text.toString())
            assertEquals("TR-A", card.findViewById<TextView>(R.id.tag).text.toString())
            assertEquals(context.getString(R.string.equipment_not_informed), card.findViewById<TextView>(R.id.equipmentType).text.toString())
            assertEquals(context.getString(R.string.equipment_not_informed), card.findViewById<TextView>(R.id.location).text.toString())
            card.findViewById<View>(R.id.viewEquipment).performClick()
        }
        await("details opened with the equipment id") { opened.ids.toList() == listOf("a") }
        instrumentation.removeMonitor(opened)
        setSearch("  sn-17 ")
        awaitItems(1)
        setSearch(" tr-b ")
        await("the new search replaces the result") { check { activity ->
            list(activity).findViewHolderForAdapterPosition(1)?.itemView?.findViewById<TextView>(R.id.tag)?.text == "TR-B"
        } }
        onActivity { activity ->
            val card = list(activity).findViewHolderForAdapterPosition(1)!!.itemView
            assertEquals("TR-B", card.findViewById<TextView>(R.id.tag).text.toString())
            listOf(R.id.serialNumber, R.id.equipmentType, R.id.location).forEach {
                assertEquals(context.getString(R.string.equipment_not_informed), card.findViewById<TextView>(it).text.toString())
            }
        }
        setSearch("no matching equipment")
        awaitState(R.string.equipment_no_matches)
        awaitItems(0)
        setSearch("   ")
        awaitItems(3)
        assertEquals(listOf(null, "sn-17", "tr-b", "no matching equipment", null), requests.map { it.url.queryParameter("search") })
    }

    @Test
    fun nameplateTagIsShownAndSearchableInsteadOfTheSerialNumber() {
        body = """[{"id":"a","serialNumber":"SN-17","tag":"SN-17","equipmentTag":"TR-PLACA"},{"id":"b","serialNumber":"SN-18","tag":"SN-18"}]"""
        launch()
        awaitItems(2)
        setSearch("tr-placa")
        awaitItems(1)
        onActivity { activity ->
            val card = list(activity).findViewHolderForAdapterPosition(1)!!.itemView
            assertEquals("TR-PLACA", card.findViewById<TextView>(R.id.tag).text.toString())
        }
    }

    @Test
    fun statusFilterCountsAndListFollowTheServerSearch() {
        body = STATUS_FIXTURE
        launch()
        awaitItems(5)
        await("status counts available") { check { it.findViewById<View>(R.id.statusFilterSection).isShown } }
        onActivity { activity ->
            assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.statusFilterSection).visibility)
            assertEquals(
                listOf("Todos (4)", "Não conforme (1)", "Alerta (0)", "Normal (2)", "Sem resultado (1)"),
                visibleChips(activity),
            )
            assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.statusFilterHint).visibility)
            assertEquals("Normal", text(card(activity, 1), R.id.status))
            assertEquals(View.GONE, card(activity, 3).findViewById<View>(R.id.statusField).visibility)
            activity.findViewById<Chip>(R.id.statusNormal).performClick()
        }
        awaitItems(2)
        onActivity { assertEquals(listOf("SN-1", "SN-4"), (1..2).map { position -> text(card(it, position), R.id.serialNumber) }) }
        setSearch("sn-4")
        awaitItems(1)
        await("counts reflect the search") { check { it.findViewById<Chip>(R.id.statusNormal)?.text == "Normal (1)" } }
        onActivity { assertEquals(listOf("Todos (1)", "Não conforme (0)", "Alerta (0)", "Normal (1)", "Sem resultado (0)"), visibleChips(it)) }
        setSearch("sn-2")
        awaitState(R.string.equipment_no_matches)
        awaitItems(0)
        setSearch("nothing")
        await("the empty search reached the API") { requests.lastOrNull()?.url?.queryParameter("search") == "nothing" }
        awaitItems(0)
        setSearch("")
        awaitItems(2)
        scenario!!.recreate()
        awaitItems(2)
        onActivity { activity ->
            assertTrue("the chosen situation survives recreation", activity.findViewById<Chip>(R.id.statusNormal).isChecked)
            activity.findViewById<Chip>(R.id.statusAll).performClick()
        }
        awaitItems(5)
        assertEquals("normal", requests.toList()[requests.size - 2].url.queryParameter("status"))
        assertNull(requests.last().url.queryParameter("status"))
        assertTrue(requestedPages().all { it == "1" })
    }

    @Test
    fun withoutAnySituationTheFilterAndTheCardFieldStayHidden() {
        launch()
        awaitItems(3)
        onActivity { activity ->
            assertEquals(View.GONE, activity.findViewById<View>(R.id.statusFilterSection).visibility)
            assertEquals(View.GONE, card(activity, 1).findViewById<View>(R.id.statusField).visibility)
        }
    }

    @Test
    fun theUnclassifiedOptionAppearsOnlyWhenSomeEquipmentIsInIt() {
        body = """[{"id":"x","serialNumber":"SN-X","tag":"TR-X","status":{"overall":"sem-classificacao"}}]"""
        launch()
        awaitItems(1)
        await("status counts available") { check { it.findViewById<View>(R.id.statusFilterSection).isShown } }
        onActivity { activity ->
            assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.statusUnclassified).visibility)
            assertEquals("Sem classificação (1)", activity.findViewById<Chip>(R.id.statusUnclassified).text.toString())
            assertEquals(View.GONE, activity.findViewById<View>(R.id.statusFilterHint).visibility)
            assertEquals("Sem classificação", text(card(activity, 1), R.id.status))
        }
    }

    @Test
    fun missingOrBlankCardValuesAllUseThePlaceholder() {
        body = """[{"id":"blank","serialNumber":" ","tag":"","type":null}]"""
        launch()
        awaitItems(1)
        onActivity { activity ->
            val card = list(activity).findViewHolderForAdapterPosition(1)!!.itemView
            listOf(R.id.serialNumber, R.id.tag, R.id.equipmentType, R.id.location).forEach {
                assertEquals(context.getString(R.string.equipment_not_informed), card.findViewById<TextView>(it).text.toString())
            }
        }
    }

    @Test
    fun emptyServerResponseHasDistinctEmptyState() {
        body = "[]"
        launch()
        awaitState(R.string.equipment_empty)
        awaitItems(0)
        setSearch("anything")
        awaitState(R.string.equipment_no_matches)
        onActivity { assertEquals(View.GONE, it.findViewById<View>(R.id.retry).visibility) }
    }

    @Test
    fun serverAndNetworkFailuresAllowRetryWithoutShowingFailedData() {
        status = 503
        launch()
        awaitState(R.string.equipment_loading_error)
        awaitItems(0)
        status = 200
        responseGate = CountDownLatch(1)
        onActivity { it.findViewById<View>(R.id.retry).performClick() }
        await("retry is loading with no equipment cards") { check {
            it.findViewById<View>(R.id.loading)?.visibility == View.VISIBLE && list(it).adapter!!.itemCount == 1
        } }
        responseGate!!.countDown()
        awaitItems(3)
        offline = true
        scenario!!.recreate()
        awaitState(R.string.equipment_loading_error)
        awaitItems(0)
        offline = false
        onActivity { it.findViewById<View>(R.id.retry).performClick() }
        awaitItems(3)
        assertEquals(4, requests.size)
    }

    @Test
    fun scrollingRequestsTheNextPageAndKeepsTheVisiblePosition() {
        numberedTotal = 45
        gatedPage = 2
        responseGate = CountDownLatch(1)
        launch()
        awaitItems(20, hasMore = true)
        assertEquals(listOf("1"), requestedPages())
        onActivity { (list(it).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(12, 0) }
        await("scrolled to the middle of the first page") { check {
            (list(it).layoutManager as LinearLayoutManager).findFirstVisibleItemPosition() == 12
        } }
        onActivity { list(it).scrollBy(0, dp(1400)) }
        await("approaching the end requests page two") { requestedPages() == listOf("1", "2") }
        onActivity { (list(it).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(21, 0) }
        await("footer tells the progress") { check {
            it.findViewById<TextView>(R.id.moreMessage)?.text == context.getString(R.string.list_loading_more, 20, 45) &&
                it.findViewById<View>(R.id.moreRetry)?.visibility == View.GONE
        } }
        onActivity { (list(it).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(8, -15) }
        await("scrolled to equipment 8") { check { (list(it).layoutManager as LinearLayoutManager).findFirstVisibleItemPosition() == 8 } }
        var top = 0
        onActivity { top = list(it).findViewHolderForAdapterPosition(8)!!.itemView.top }
        responseGate!!.countDown()
        awaitItems(40, hasMore = true)
        onActivity {
            assertEquals(8, (list(it).layoutManager as LinearLayoutManager).findFirstVisibleItemPosition())
            assertEquals("arriving pages never move what the client reads", top, list(it).findViewHolderForAdapterPosition(8)!!.itemView.top)
        }
        assertEquals(listOf("1", "2"), requestedPages())
        clickLoadMore()
        awaitItems(45)
        assertEquals(listOf("1", "2", "3"), requestedPages())
    }

    @Test
    fun searchStartsAtPageOneAndDoesNotKeepAnEarlierRequest() {
        numberedTotal = 45
        gatedPage = 2
        responseGate = CountDownLatch(1)
        launch()
        awaitItems(20, hasMore = true)
        clickLoadMore()
        await("second unfiltered page is in flight") { requestedPages() == listOf("1", "2") }
        setSearch("SN-45")
        awaitItems(1)
        assertEquals("SN-45", requests.last().url.queryParameter("search"))
        assertEquals(listOf("1", "2", "1"), requestedPages())
        onActivity { assertEquals("SN-45", text(card(it, 1), R.id.serialNumber)) }
        responseGate!!.countDown()
        setSearch("SN-99")
        awaitState(R.string.equipment_no_matches)
        assertEquals(listOf("1", "2", "1", "1"), requestedPages())
    }

    @Test
    fun failedPageKeepsWhatArrivedAndRetryResumesFromIt() {
        numberedTotal = 45
        failingPage = 2
        launch()
        awaitItems(20, hasMore = true)
        clickLoadMore()
        await("second page requested") { requestedPages() == listOf("1", "2") }
        onActivity {
            assertEquals(View.GONE, it.findViewById<View>(R.id.equipmentState).visibility)
            assertEquals(View.GONE, it.findViewById<View>(R.id.retry).visibility)
            (list(it).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(21, 0)
        }
        await("footer reports the failure and offers retry") { check {
            it.findViewById<TextView>(R.id.moreMessage)?.text == context.getString(R.string.list_partial_error, 20, 45) &&
                it.findViewById<View>(R.id.moreLoading)?.visibility == View.GONE &&
                it.findViewById<View>(R.id.moreRetry)?.visibility == View.VISIBLE
        } }
        failingPage = null
        onActivity { it.findViewById<View>(R.id.moreRetry).performClick() }
        awaitItems(40, hasMore = true)
        assertEquals(listOf("1", "2", "2"), requestedPages())
    }

    @Test
    fun recreationRestoresAPositionBeyondTheFirstPage() {
        numberedTotal = 45
        launch()
        awaitItems(20, hasMore = true)
        clickLoadMore()
        awaitItems(40, hasMore = true)
        onActivity { (list(it).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(35, -20) }
        await("scrolled to equipment 35") { check { (list(it).layoutManager as LinearLayoutManager).findFirstVisibleItemPosition() == 35 } }
        scenario!!.recreate()
        awaitItems(40, hasMore = true)
        await("position restored once its page arrived") { check {
            (list(it).layoutManager as LinearLayoutManager).findFirstVisibleItemPosition() == 35
        } }
        assertEquals(listOf("1", "2", "1", "2"), requestedPages())
    }

    @Test
    fun headerGreetsTheSignedInClient() {
        launch()
        awaitItems(3)
        onActivity {
            assertEquals(context.getString(R.string.portal_greeting, "Test Client"), it.findViewById<TextView>(R.id.quotes_greeting).text.toString())
        }
    }

    @Test
    fun unauthorizedClearsSessionAndReturnsToLogin() {
        status = 401
        launch()
        await("Login shown after unauthorized response") { TestSession.loginVisible() }
        assertNull(context.portalApplication.sessions.current)
    }

    @Test
    fun missingAndBlankSessionsReturnToLoginWithoutRequestingEquipment() {
        listOf(null, "  ").forEach { token ->
            launch(token)
            await("Login shown") {
                var login = false
                instrumentation.runOnMainSync {
                    login = ActivityLifecycleMonitorRegistry.getInstance().getActivitiesInStage(Stage.RESUMED).any { it is LoginActivity }
                }
                login
            }
            scenario?.close()
            scenario = null
        }
        assertTrue(requests.isEmpty())
    }

    @Test
    fun recreationReloadsAndRestoresFilteredListPositionAndOpenDrawer() {
        body = (1..30).joinToString(prefix = "[", postfix = "]") {
            """{"id":"$it","serialNumber":"SN-$it","tag":"TR-$it"}"""
        }
        launch()
        awaitItems(20, hasMore = true)
        setSearch("  tr- ")
        await("search reaches the API") { requests.lastOrNull()?.url?.queryParameter("search") == "tr-" }
        awaitItems(20, hasMore = true)
        onActivity { (list(it).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(12, -20) }
        await("scrolled to equipment 12") { check { (list(it).layoutManager as LinearLayoutManager).findFirstVisibleItemPosition() == 12 } }
        var offset = 0
        onActivity {
            offset = list(it).findViewHolderForAdapterPosition(12)!!.itemView.top
            it.findViewById<View>(R.id.menuButton).performClick()
        }
        await("drawer open") { check { it.findViewById<DrawerLayout>(R.id.portalDrawer).isDrawerOpen(Gravity.RIGHT) } }
        scenario!!.recreate()
        awaitItems(20, hasMore = true)
        await("filtered list position restored after reload") { check {
            val manager = list(it).layoutManager as LinearLayoutManager
            manager.findFirstVisibleItemPosition() == 12 && manager.findViewByPosition(12)?.top == offset
        } }
        onActivity {
            assertTrue(it.findViewById<View>(R.id.navEquipment).isSelected)
            assertTrue(it.findViewById<DrawerLayout>(R.id.portalDrawer).isDrawerOpen(Gravity.RIGHT))
            it.findViewById<DrawerLayout>(R.id.portalDrawer).closeDrawer(Gravity.RIGHT)
            (list(it).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(0, 0)
        }
        await("search restored") { check { it.findViewById<EditText>(R.id.search)?.text?.toString() == "  tr- " } }
        assertEquals(listOf(null, "tr-", "tr-"), requests.map { it.url.queryParameter("search") })
        assertEquals(listOf("1", "1", "1"), requestedPages())
    }

    @Test
    fun compactLargeTextCardsSearchKeyboardAndDrawerStayReachable() {
        val originalFontScale = shell("settings get system font_scale").trim()
        try {
            shell("settings put system font_scale 1.5")
            launch()
            awaitItems(3)
            await("enlarged text applied") { check { it.resources.configuration.fontScale == 1.5f } }
            onActivity { activity ->
                val root = activity.findViewById<View>(R.id.equipmentRoot)
                root.layoutParams = root.layoutParams.apply { width = dp(320) }
            }
            await("320dp viewport") { check { it.findViewById<View>(R.id.equipmentRoot).width == dp(320) } }
            capture("equipment-compact-320-font-150.png")
            onActivity { activity ->
                val search = activity.findViewById<EditText>(R.id.search)
                assertEquals(context.getString(R.string.equipment_search_hint), search.hint)
                search.requestFocus()
                activity.getSystemService(InputMethodManager::class.java).showSoftInput(search, InputMethodManager.SHOW_IMPLICIT)
            }
            await("keyboard appears without hiding the portal menu") { check {
                ViewCompat.getRootWindowInsets(it.findViewById(R.id.equipmentRoot))?.isVisible(WindowInsetsCompat.Type.ime()) == true
            } }
            onActivity { activity ->
                val search = activity.findViewById<EditText>(R.id.search)
                activity.getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(search.windowToken, 0)
                search.clearFocus()
                (list(activity).layoutManager as LinearLayoutManager).scrollToPositionWithOffset(3, 0)
            }
            await("last card button fully reachable") { check {
                val button = list(it).findViewHolderForAdapterPosition(3)?.itemView?.findViewById<View>(R.id.viewEquipment)
                val visible = Rect()
                button != null && button.getLocalVisibleRect(visible) && visible.width() == button.width && visible.height() == button.height
            } }
            onActivity { activity ->
                val card = list(activity).findViewHolderForAdapterPosition(3)!!.itemView
                listOf(R.id.serialNumber, R.id.tag, R.id.equipmentType, R.id.location).forEach {
                    val text = card.findViewById<TextView>(it)
                    assertTrue("field text has no ellipsis", (0 until text.layout.lineCount).all { line -> text.layout.getEllipsisCount(line) == 0 })
                }
                val button = card.findViewById<View>(R.id.viewEquipment)
                assertTrue(button.width >= dp(48) && button.height >= dp(48))
            }
            capture("equipment-compact-320-font-150-card.png")
            onActivity { it.findViewById<View>(R.id.menuButton).performClick() }
            await("equipment drawer open at compact width") { check { it.findViewById<DrawerLayout>(R.id.portalDrawer).isDrawerOpen(Gravity.RIGHT) } }
            onActivity { activity ->
                assertTrue(activity.findViewById<View>(R.id.navEquipment).isSelected)
                listOf(R.id.navQuotes, R.id.navReports, R.id.navEquipment, R.id.logoutButton).forEach {
                    val target = activity.findViewById<View>(it)
                    assertTrue(target.width >= dp(48) && target.height >= dp(48))
                }
            }
            capture("equipment-compact-320-font-150-drawer.png")
            } finally {
            if (originalFontScale == "null") shell("settings delete system font_scale")
            else shell("settings put system font_scale $originalFontScale")
        }
    }

    private fun launch(token: String? = "equipment-session") {
        val intent = Intent(context, EquipmentActivity::class.java)
        TestSession.start(context, token)
        scenario = ActivityScenario.launch(intent)
    }

    private fun list(activity: EquipmentActivity) = activity.findViewById<RecyclerView>(R.id.equipmentList)
    private fun onActivity(action: (EquipmentActivity) -> Unit) = scenario!!.onActivity(action)
    private fun check(condition: (EquipmentActivity) -> Boolean): Boolean {
        var result = false
        onActivity { result = condition(it) }
        return result
    }
    private fun setSearch(text: String) = onActivity { it.findViewById<EditText>(R.id.search).setText(text) }
    private fun card(activity: EquipmentActivity, position: Int) = list(activity).findViewHolderForAdapterPosition(position)!!.itemView
    private fun text(view: View, id: Int) = view.findViewById<TextView>(id).text.toString()
    private fun visibleChips(activity: EquipmentActivity): List<String> {
        val group = activity.findViewById<ChipGroup>(R.id.statusFilter)
        return (0 until group.childCount).map(group::getChildAt).filter { it.visibility == View.VISIBLE }
            .map { (it as Chip).text.toString() }
    }
    private fun requestedPages() = requests.map { it.url.queryParameter("page") }
    private fun clickLoadMore() {
        onActivity {
            val list = list(it)
            list.scrollToPosition(list.adapter!!.itemCount - 1)
        }
        await("load more available") { check {
            it.findViewById<TextView>(R.id.moreRetry)?.let { button ->
                button.isShown && button.text == context.getString(R.string.equipment_load_more)
            } == true
        } }
        onActivity { it.findViewById<View>(R.id.moreRetry).performClick() }
    }

    private fun awaitItems(count: Int, hasMore: Boolean = false) = await("$count equipment cards") { check {
        val expectedItems = count + if (hasMore) 2 else 1
        list(it).adapter!!.itemCount == expectedItems && !list(it).isComputingLayout && !list(it).hasPendingAdapterUpdates() &&
            it.findViewById<View>(R.id.loading)?.visibility != View.VISIBLE
    } }
    private fun awaitState(message: Int) = await("equipment state $message") { check {
        it.findViewById<TextView>(R.id.equipmentState)?.text == context.getString(message)
    } }
    private fun await(message: String, condition: () -> Boolean) {
        val end = SystemClock.uptimeMillis() + 15_000
        while (SystemClock.uptimeMillis() < end) {
            if (condition()) return
            Thread.sleep(50)
        }
        assertTrue(message, condition())
    }
    private fun dp(value: Int) = (value * context.resources.displayMetrics.density + 0.5f).toInt()
    private fun shell(command: String): String = android.os.ParcelFileDescriptor.AutoCloseInputStream(
        instrumentation.uiAutomation.executeShellCommand(command),
    ).use { it.readBytes().toString(Charsets.UTF_8) }
    private fun capture(name: String) {
        instrumentation.waitForIdleSync()
        onActivity { activity ->
            val decor = activity.window.decorView
            val bitmap = Bitmap.createBitmap(decor.width, decor.height, Bitmap.Config.ARGB_8888)
            decor.draw(Canvas(bitmap))
            val output = InstrumentationRegistry.getArguments().getString("additionalTestOutputDir")
                ?.let(::File) ?: File(activity.getExternalFilesDir(null), "portal-verification")
            assertTrue(output.exists() || output.mkdirs())
            File(output, name).outputStream().use { assertTrue(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
            bitmap.recycle()
        }
    }

    /** Records the details intents and keeps the list on screen. */
    private class OpenedDetails : Instrumentation.ActivityMonitor() {
        val ids = ConcurrentLinkedQueue<String>()
        override fun onStartActivity(intent: Intent): Instrumentation.ActivityResult? {
            if (intent.component?.className != EquipmentDetailsActivity::class.java.name) return null
            ids.add(intent.getStringExtra(EquipmentDetailsActivity.EXTRA_EQUIPMENT_ID).orEmpty())
            return Instrumentation.ActivityResult(Activity.RESULT_CANCELED, null)
        }
    }

    private companion object {
        const val SYNC_IDLE = """{"running":false,"done":0,"total":0}"""

        /** Uma de cada situação, e uma ainda sem situação, na ordem da API. */
        const val STATUS_FIXTURE = """[
            {"id":"1","serialNumber":"SN-1","tag":"TR-1","status":{"overall":"normal"}},
            {"id":"2","serialNumber":"SN-2","tag":"TR-2","status":{"overall":"nao-conforme"}},
            {"id":"3","serialNumber":"SN-3","tag":"TR-3","status":null},
            {"id":"4","serialNumber":"SN-4","tag":"TR-4","status":{"overall":"normal"}},
            {"id":"5","serialNumber":"SN-5","tag":"TR-5","status":{"overall":"sem-laudo"}}
        ]"""

        const val FIXTURE = """[
            {"id":"a","serialNumber":"SN-17","tag":"TR-A","type":null,"location":null},
            {"id":"b","serialNumber":null,"tag":"TR-B","type":"","location":" "},
            {"id":"c","serialNumber":"long serial number that must wrap without clipping","tag":"TR-C"}
        ]"""
    }
}
