package br.ufpr.lab_mobile.controller

import androidx.annotation.StringRes
import br.ufpr.lab_mobile.R
import br.ufpr.lab_mobile.model.EquipmentStatus
import br.ufpr.lab_mobile.service.EquipmentStatusEvent
import br.ufpr.lab_mobile.service.EquipmentStatusService
import br.ufpr.lab_mobile.service.EquipmentStatusUnavailable
import br.ufpr.lab_mobile.service.EquipmentSyncProgress
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.takeWhile
import kotlinx.coroutines.launch

internal data class EquipmentStatusSyncState(
    val available: Boolean = false,
    val submitting: Boolean = false,
    val progress: EquipmentSyncProgress? = null,
    @get:StringRes val message: Int? = null,
) {
    val busy: Boolean get() = submitting || progress != null
}

/** Coordena o pedido do usuário e os avisos da fila enquanto a tela está aberta. */
internal class EquipmentStatusSync(
    private val service: EquipmentStatusService,
    private val render: (EquipmentStatusSyncState) -> Unit,
    private val updateEquipment: (String, EquipmentStatus) -> Unit,
    private val reloadEquipment: () -> Unit,
) {
    private var state = EquipmentStatusSyncState()
    private var unavailable = false
    private var connectedBefore = false
    private var progressRevision = 0

    suspend fun observe() = coroutineScope {
        while (!unavailable && !readProgress()) delay(3_000L)
        if (unavailable) return@coroutineScope

        var progressRequest: Job? = null
        fun checkProgress() {
            progressRequest?.cancel()
            progressRequest = launch { readProgress() }
        }

        service.events().takeWhile { !unavailable }.collect { event ->
            when (event) {
                EquipmentStatusEvent.Connected -> {
                    if (connectedBefore) reloadEquipment()
                    connectedBefore = true
                    checkProgress()
                }
                EquipmentStatusEvent.Disconnected -> if (state.progress != null) checkProgress() else Unit
                EquipmentStatusEvent.Reload -> {
                    checkProgress()
                    reloadEquipment()
                }
                is EquipmentStatusEvent.Updated -> updateEquipment(event.id, event.status)
                is EquipmentStatusEvent.Progress -> {
                    progressRevision++
                    show(state.copy(progress = event.value.takeIf { it.running }))
                }
                is EquipmentStatusEvent.Finished -> {
                    progressRevision++
                    show(state.copy(
                        progress = null,
                        message = if (event.failed) R.string.equipment_sync_error else null,
                    ))
                    reloadEquipment()
                }
            }
        }
        progressRequest?.cancel()
    }

    suspend fun start() {
        if (!state.available || state.busy) return
        val revision = ++progressRevision
        show(state.copy(submitting = true, message = null))
        try {
            val result = service.start()
            // A fila pode terminar e avisar a tela antes de o POST responder.
            if (revision == progressRevision) {
                show(state.copy(
                    progress = result.takeIf { it.running },
                    message = if (result.running) null else R.string.equipment_sync_nothing_pending,
                ))
                if (!result.running) reloadEquipment()
            }
        } catch (error: CancellationException) {
            throw error
        } catch (_: EquipmentStatusUnavailable) {
            markUnavailable()
        } catch (_: Exception) {
            show(state.copy(message = R.string.equipment_sync_error))
        } finally {
            show(state.copy(submitting = false))
        }
    }

    private suspend fun readProgress(): Boolean {
        if (unavailable || state.submitting) return true
        val revision = progressRevision
        return try {
            val result = service.progress()
            if (!unavailable && !state.submitting && revision == progressRevision) {
                val finished = state.progress != null && !result.running
                show(state.copy(available = true, progress = result.takeIf { it.running }))
                if (finished) reloadEquipment()
            }
            true
        } catch (error: CancellationException) {
            throw error
        } catch (_: EquipmentStatusUnavailable) {
            markUnavailable()
            true
        } catch (_: Exception) {
            false
        }
    }

    private fun markUnavailable() {
        unavailable = true
        show(EquipmentStatusSyncState())
    }

    private fun show(next: EquipmentStatusSyncState) {
        if (state == next) return
        state = next
        render(next)
    }
}
