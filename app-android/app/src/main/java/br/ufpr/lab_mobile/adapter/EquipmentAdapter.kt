package br.ufpr.lab_mobile.adapter

import android.content.res.ColorStateList
import android.view.LayoutInflater
import android.view.ViewGroup
import android.widget.TextView
import androidx.annotation.ColorRes
import androidx.core.content.ContextCompat
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import br.ufpr.lab_mobile.R
import br.ufpr.lab_mobile.databinding.ItemEquipmentBinding
import br.ufpr.lab_mobile.model.Equipment
import br.ufpr.lab_mobile.model.OverallStatus
import com.google.android.material.chip.Chip

class EquipmentAdapter(private val onViewEquipment: (Equipment) -> Unit) :
    GrowingListAdapter<Equipment, EquipmentAdapter.EquipmentViewHolder>() {

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) = EquipmentViewHolder(
        ItemEquipmentBinding.inflate(LayoutInflater.from(parent.context), parent, false),
    )

    override fun onBindViewHolder(holder: EquipmentViewHolder, position: Int) = holder.bind(items[position])

    inner class EquipmentViewHolder(private val binding: ItemEquipmentBinding) : RecyclerView.ViewHolder(binding.root) {
        fun bind(equipment: Equipment) = with(binding) {
            fun String?.display() = this?.takeIf(String::isNotBlank)
                ?: root.context.getString(R.string.equipment_not_informed)
            serialNumber.text = equipment.serialNumber.display()
            tag.text = equipment.displayTag.display()
            equipmentType.text = equipment.type.display()
            location.text = equipment.location.display()
            // Sem situação, o campo some: a quantidade do filtro já explica quem ainda não tem.
            val situation = equipment.overallStatus
            statusField.isVisible = situation != null
            if (situation != null) status.showOverallStatus(situation)
            viewEquipment.contentDescription = root.context.getString(
                R.string.equipment_view_accessibility, serialNumber.text, tag.text,
            )
            viewEquipment.setOnClickListener { onViewEquipment(equipment) }
        }
    }
}

internal val OverallStatus.label: Int
    get() = when (this) {
        OverallStatus.NON_COMPLIANT -> R.string.health_classification_non_compliant
        OverallStatus.ALERT -> R.string.health_classification_alert
        OverallStatus.NORMAL -> R.string.health_classification_normal
        OverallStatus.NO_REPORT -> R.string.equipment_status_no_report
        OverallStatus.UNCLASSIFIED -> R.string.equipment_status_unclassified
    }

/** As três situações que classificam usam as cores da classificação; as outras ficam neutras. */
@get:ColorRes
internal val OverallStatus.pillBackground: Int get() = classification?.pillBackground ?: R.color.lactec_line

@get:ColorRes
internal val OverallStatus.pillInk: Int get() = classification?.pillInk ?: R.color.lactec_ink

/** O chip do filtro com as cores da etiqueta, para a escolha casar com os cartões. */
internal fun Chip.paintStatus(status: OverallStatus) {
    val background = ContextCompat.getColor(context, status.pillBackground)
    val ink = ContextCompat.getColor(context, status.pillInk)
    chipBackgroundColor = ColorStateList.valueOf(background)
    setTextColor(ink)
    checkedIconTint = ColorStateList.valueOf(ink)
}

internal fun TextView.showOverallStatus(status: OverallStatus) {
    setText(status.label)
    paintPill(status.pillBackground, status.pillInk)
}
