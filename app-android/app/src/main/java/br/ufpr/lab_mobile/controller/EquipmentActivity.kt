package br.ufpr.lab_mobile.controller

import android.os.Bundle
import android.os.Parcelable
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.TextView
import androidx.activity.enableEdgeToEdge
import androidx.core.content.ContextCompat
import androidx.core.os.BundleCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isVisible
import androidx.core.widget.doAfterTextChanged
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.recyclerview.widget.ConcatAdapter
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import br.ufpr.lab_mobile.R
import br.ufpr.lab_mobile.adapter.EquipmentAdapter
import br.ufpr.lab_mobile.adapter.FixedViewAdapter
import br.ufpr.lab_mobile.adapter.ListFooterAdapter
import br.ufpr.lab_mobile.adapter.label
import br.ufpr.lab_mobile.adapter.paintStatus
import br.ufpr.lab_mobile.databinding.ActivityEquipmentBinding
import br.ufpr.lab_mobile.databinding.EquipmentListHeaderBinding
import br.ufpr.lab_mobile.model.Equipment
import br.ufpr.lab_mobile.model.EquipmentStatus
import br.ufpr.lab_mobile.model.OverallStatus
import br.ufpr.lab_mobile.service.EquipmentApiService
import br.ufpr.lab_mobile.service.EquipmentService
import br.ufpr.lab_mobile.service.EquipmentStatusService
import br.ufpr.lab_mobile.service.PagedList
import br.ufpr.lab_mobile.service.RetrofitProvider
import com.google.android.material.chip.Chip
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

class EquipmentActivity : PortalActivity() {
    private lateinit var binding: ActivityEquipmentBinding
    private lateinit var header: EquipmentListHeaderBinding
    private var portalDrawer: PortalDrawer? = null
    private lateinit var equipmentService: EquipmentService
    private lateinit var statusService: EquipmentStatusService
    private lateinit var equipment: PagedList<Equipment>
    private val updatedStatuses = mutableMapOf<String, EquipmentStatus>()
    private var status: LoadStatus = LoadStatus.Loading
    private var requestJob: Job? = null
    private var reloadPending = false
    private var nextPagePending = false
    private var savedListPosition: Parcelable? = null
    private var pagesToRestore = 0
    /** Busca já enviada à API; o texto digitado só vira esta depois do intervalo de digitação. */
    private var appliedSearch: String = ""
    /** Quantidades por situação, contadas pela API; `null` enquanto não há resposta. */
    private var statusCounts: Map<OverallStatus, Int>? = null
    private var searchJob: Job? = null
    private var countsJob: Job? = null
    /** Situação escolhida no filtro; `null` é Todos. */
    private var statusFilter: OverallStatus? = null
    private lateinit var statusChips: List<Pair<Chip, OverallStatus?>>
    private val equipmentAdapter = EquipmentAdapter { EquipmentDetailsActivity.open(this, it.id) }
    private val footerAdapter = ListFooterAdapter { loadEquipment() }

    override val greeting: TextView? get() = if (::header.isInitialized) header.quotesGreeting else null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (!hasSession) return
        enableEdgeToEdge()
        binding = ActivityEquipmentBinding.inflate(layoutInflater)
        setContentView(binding.root)
        ViewCompat.setOnApplyWindowInsetsListener(binding.equipmentRoot) { view, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            val keyboard = insets.getInsets(WindowInsetsCompat.Type.ime())
            view.setPadding(bars.left, bars.top, bars.right, maxOf(bars.bottom, keyboard.bottom))
            insets
        }
        portalDrawer = PortalDrawer(this, PortalDestination.EQUIPMENT)
        val retrofit = RetrofitProvider.retrofit(getString(R.string.api_base_url))
        equipmentService = EquipmentService(retrofit.create(EquipmentApiService::class.java))
        statusService = EquipmentStatusService(retrofit)
        val searchText = savedInstanceState?.getString(STATE_SEARCH).orEmpty()
        appliedSearch = searchText.trim()
        statusFilter = savedInstanceState?.getString(STATE_STATUS_FILTER)?.let(OverallStatus::valueOf)
        equipment = equipmentService.equipment(appliedSearch, statusFilter)
        val layoutManager = LinearLayoutManager(this)
        binding.equipmentList.layoutManager = layoutManager
        header = EquipmentListHeaderBinding.inflate(layoutInflater, binding.equipmentList, false)
        // The header scrolls with the cards so enlarged text and the keyboard leave every field reachable.
        binding.equipmentList.adapter = ConcatAdapter(FixedViewAdapter(header.root), equipmentAdapter, footerAdapter)
        binding.equipmentList.addOnScrollListener(object : RecyclerView.OnScrollListener() {
            override fun onScrollStateChanged(recyclerView: RecyclerView, newState: Int) {
                // Quem rolou a lista não quer ser levado de volta quando a próxima página chegar.
                if (newState != RecyclerView.SCROLL_STATE_IDLE) clearSavedPosition()
            }

            override fun onScrolled(recyclerView: RecyclerView, dx: Int, dy: Int) {
                if (dy <= 0 || status != LoadStatus.MoreAvailable) return
                // O cabeçalho ocupa a posição zero. O último card tem posição igual ao tamanho do adapter.
                if (layoutManager.findLastVisibleItemPosition() >= equipmentAdapter.itemCount - PREFETCH_DISTANCE) {
                    recyclerView.post {
                        if (status == LoadStatus.MoreAvailable && !isFinishing) loadEquipment()
                    }
                }
            }
        })
        savedListPosition = savedInstanceState?.let {
            BundleCompat.getParcelable(it, STATE_LIST_POSITION, Parcelable::class.java)
        }
        if (savedListPosition != null) pagesToRestore = savedInstanceState?.getInt(STATE_LOADED_PAGES) ?: 0
        header.search.setText(searchText)
        header.search.doAfterTextChanged { typed ->
            val term = typed?.toString().orEmpty().trim()
            searchJob?.cancel()
            searchJob = lifecycleScope.launch {
                delay(SEARCH_DELAY_MILLIS)
                if (term == appliedSearch) return@launch
                appliedSearch = term
                clearSavedPosition()
                layoutManager.scrollToPositionWithOffset(0, 0)
                loadEquipment(reload = true, narrowed = true)
                loadStatusCounts()
            }
        }
        header.search.setOnEditorActionListener { view, action, _ ->
            if (action != EditorInfo.IME_ACTION_SEARCH) false
            else {
                getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(view.windowToken, 0)
                view.clearFocus()
                true
            }
        }
        setUpStatusFilter()
        header.retry.setOnClickListener { loadEquipment() }
        loadEquipment()

        loadStatusCounts()
        val sync = EquipmentStatusSync(
            statusService,
            render = ::renderSync,
            updateEquipment = { id, status ->
                val loaded = equipment.items.any { it.id == id }
                if (loaded || requestJob?.isActive == true) {
                    val changed = updatedStatuses.put(id, status) != status
                    if (loaded && changed) render()
                }
            },
            reloadEquipment = {
                loadEquipment(reload = true)
                loadStatusCounts()
            },
        )
        header.syncEquipment.setOnClickListener { lifecycleScope.launch { sync.start() } }
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) { sync.observe() }
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        if (::header.isInitialized) {
            val searchText = header.search.text?.toString().orEmpty()
            outState.putString(STATE_SEARCH, searchText)
            outState.putString(STATE_STATUS_FILTER, statusFilter?.name)
            if (searchText.trim() == appliedSearch) {
                outState.putParcelable(STATE_LIST_POSITION, savedListPosition ?: binding.equipmentList.layoutManager?.onSaveInstanceState())
                outState.putInt(STATE_LOADED_PAGES, maxOf(pagesToRestore, equipment.pagesLoaded))
            }
        }
        super.onSaveInstanceState(outState)
    }

    /**
     * [narrowed] diz que a busca ou a situação mudaram, e aí a leitura em andamento responde a
     * outra pergunta: ela é cancelada em vez de enfileirada, senão a lista segue enchendo com o
     * recorte antigo enquanto o chip já mostra o novo.
     */
    private fun loadEquipment(reload: Boolean = false, narrowed: Boolean = false) {
        if (requestJob?.isActive == true) {
            if (narrowed) {
                requestJob?.cancel()
                reloadPending = false
                nextPagePending = false
            } else {
                if (reload) reloadPending = true
                else if (status == LoadStatus.MoreAvailable) nextPagePending = true
                return
            }
        }

        val next = if (reload) equipmentService.equipment(appliedSearch, statusFilter) else equipment
        val pagesToLoad = when {
            narrowed -> 1
            reload -> equipment.pagesLoaded.coerceAtLeast(1)
            else -> maxOf(next.pagesLoaded + 1, pagesToRestore)
        }
        val silent = reload && !narrowed && equipment.items.isNotEmpty()
        val statusesBeforeReload = if (reload) updatedStatuses.toMap() else emptyMap()
        if (!silent) {
            equipment = next
            status = LoadStatus.Loading
            render()
        }
        requestJob = lifecycleScope.launch {
            try {
                while (!next.isComplete && next.pagesLoaded < pagesToLoad) {
                    next.loadNextPage()
                    if (!silent) render()
                }
                equipment = next
                // A lista nova já inclui os avisos anteriores ao pedido. Os que chegaram durante a leitura ainda valem.
                if (reload) updatedStatuses.entries.removeAll { (id, value) -> statusesBeforeReload[id] === value }
                status = if (next.isComplete) LoadStatus.Complete else LoadStatus.MoreAvailable
            } catch (error: CancellationException) {
                throw error
            } catch (error: Exception) {
                if (!silent) status = loadFailure(error, R.string.equipment_loading_error, hasSession = sessions.current != null)
            }
            if (updatedStatuses.isNotEmpty()) {
                updatedStatuses.keys.retainAll(equipment.items.mapTo(hashSetOf(), Equipment::id))
            }
            render()
            requestJob = null
            val refresh = reloadPending
            val loadMore = nextPagePending && status == LoadStatus.MoreAvailable
            reloadPending = false
            if (!refresh) nextPagePending = false
            if (refresh || loadMore) loadEquipment(reload = refresh)
        }
    }

    private fun renderSync(state: EquipmentStatusSyncState) {
        val progress = state.progress
        header.syncEquipment.isVisible = state.available
        header.syncEquipment.isEnabled = state.available && !state.busy
        header.syncEquipment.text = when {
            progress != null && progress.total > 0 -> getString(R.string.equipment_sync_progress, progress.done, progress.total)
            state.busy -> getString(R.string.equipment_sync_updating)
            else -> getString(R.string.equipment_sync_action)
        }
        header.syncMessage.isVisible = state.message != null
        header.syncMessage.text = state.message?.let(::getString)
        val messageColor = if (state.message == R.string.equipment_sync_error) R.color.lactec_danger_ink else R.color.lactec_muted
        header.syncMessage.setTextColor(ContextCompat.getColor(this, messageColor))
    }

    private fun setUpStatusFilter() {
        statusChips = listOf(
            header.statusAll to null,
            header.statusNonCompliant to OverallStatus.NON_COMPLIANT,
            header.statusAlert to OverallStatus.ALERT,
            header.statusNormal to OverallStatus.NORMAL,
            header.statusNoReport to OverallStatus.NO_REPORT,
            header.statusUnclassified to OverallStatus.UNCLASSIFIED,
        )
        statusChips.forEach { (chip, status) -> status?.let(chip::paintStatus) }
        header.statusFilter.check(statusChips.first { it.second == statusFilter }.first.id)
        header.statusFilter.setOnCheckedStateChangeListener { _, checked ->
            val chosen = statusChips.firstOrNull { it.first.id == checked.firstOrNull() }?.second
            if (chosen == statusFilter) return@setOnCheckedStateChangeListener
            statusFilter = chosen
            clearSavedPosition()
            loadEquipment(reload = true, narrowed = true)
            (binding.equipmentList.layoutManager as LinearLayoutManager).scrollToPositionWithOffset(0, 0)
        }
    }

    /** Redesenha a tela a partir do que já chegou, da situação da leitura, da busca e do filtro. */
    private fun render() {
        val loaded = equipment.items.map { item ->
            updatedStatuses[item.id]?.let { item.copy(status = it) } ?: item
        }
        renderStatusFilter()
        equipmentAdapter.show(loaded)
        footerAdapter.show(listFooter(equipment, status))
        restoreListPosition()

        val status = status
        val failure = (status as? LoadStatus.Failed)?.takeIf { loaded.isEmpty() }
        val message = when {
            failure != null -> failure.message
            status != LoadStatus.Complete || loaded.isNotEmpty() -> null
            appliedSearch.isNotEmpty() -> R.string.equipment_no_matches
            statusFilter != null -> R.string.equipment_no_status_matches
            else -> R.string.equipment_empty
        }
        header.loading.isVisible = status == LoadStatus.Loading && loaded.isEmpty()
        header.equipmentState.text = message?.let(::getString)
        header.equipmentState.isVisible = message != null
        header.retry.isVisible = failure?.retryable == true
    }

    /** As quantidades seguem a busca, como no portal web: cada uma diz o que o filtro vai mostrar. */
    /**
     * As quantidades vêm contadas pela API, sobre a projeção já gravada, e não do que a lista
     * baixou até agora: a listagem varre o AutoLAB página a página e contar por ela mostraria
     * número parcial subindo na tela. "Todos" é a soma das situações, que cobrem o parque todo.
     */
    private fun renderStatusFilter() {
        val counts = statusCounts
        header.statusFilterSection.isVisible = counts != null
        if (counts == null) return
        statusChips.forEach { (chip, status) ->
            val count = if (status == null) counts.values.sum() else counts[status] ?: 0
            chip.text = getString(R.string.equipment_status_filter_option, getString(status?.label ?: R.string.equipment_status_all), count)
            // Como no portal web, "Sem classificação" só aparece quando há equipamento nela.
            if (status == OverallStatus.UNCLASSIFIED) chip.isVisible = count > 0 || statusFilter == status
        }
        header.statusFilterHint.isVisible = (counts[OverallStatus.NO_REPORT] ?: 0) > 0
    }

    /** Pede as quantidades à API; situação indisponível esconde o filtro, como no portal web. */
    private fun loadStatusCounts() {
        countsJob?.cancel()
        countsJob = lifecycleScope.launch {
            val counted = try {
                statusService.counts(appliedSearch)
            } catch (error: CancellationException) {
                throw error
            } catch (_: Exception) {
                null
            }
            statusCounts = counted
            render()
        }
    }

    private fun restoreListPosition() {
        val position = savedListPosition ?: return
        if (equipment.pagesLoaded < pagesToRestore && !equipment.isComplete) return
        binding.equipmentList.layoutManager?.onRestoreInstanceState(position)
        clearSavedPosition()
    }

    private fun clearSavedPosition() {
        savedListPosition = null
        pagesToRestore = 0
    }

    override fun onResume() {
        super.onResume()
        portalDrawer?.onResume()
    }

    private companion object {
        const val STATE_SEARCH = "equipment_search"
        const val STATE_LIST_POSITION = "equipment_list_position"
        const val STATE_LOADED_PAGES = "equipment_loaded_pages"
        const val STATE_STATUS_FILTER = "equipment_status_filter"
        const val SEARCH_DELAY_MILLIS = 400L
        const val PREFETCH_DISTANCE = 3
    }
}
