package br.ufpr.lab_mobile.model

import com.google.gson.JsonElement
import com.google.gson.JsonPrimitive
import java.math.BigDecimal

/** Indicadores de um equipamento, como devolvidos por GET /api/equipments/{id}/health. */
data class HealthIndicators(
    val tag: String?,
    val physicalChemical: PhysicalChemicalBlock?,
    val dissolvedGases: DissolvedGasBlock?,
    val oilType: OilType? = null,
) {
    val gases: HealthPanel get() = dissolvedGases?.toPanel() ?: HealthPanel.EMPTY
    val oil: HealthPanel get() = physicalChemical?.toPanel() ?: HealthPanel.EMPTY
}

data class DissolvedGasBlock(
    /** Classificação do laudo atual; ver [LabClassification]. */
    val conformity: String?,
    /** Resultado do laudo atual nas palavras do laboratório, como "Descarga elétrica". */
    val verdict: String?,
    val analysisDates: List<String?>?,
    val gases: List<DissolvedGas>?,
    /** Laudos publicados, o atual primeiro. */
    val reports: List<PublishedReport>?,
) {
    fun toPanel(): HealthPanel {
        val dates = analysisDates.orEmpty()
        val indicators = gases.orEmpty().map { gas ->
            HealthIndicator(
                key = gas.key.orEmpty(), name = gas.name.orEmpty(), formula = gas.formula.known(), unit = GAS_UNIT,
                method = null, limit = null, readings = readings(dates, gas.results),
            )
        }
        return HealthPanel(
            indicators, HIGHLIGHTED_GASES, knownDate(dates.lastOrNull()),
            LabClassification.of(conformity), verdict.known(), reports.orEmpty(),
        )
    }
}

/** Um gás ou um totalizador; o totalizador vem sem fórmula. */
data class DissolvedGas(
    val key: String?,
    val name: String?,
    val formula: String?,
    val results: List<JsonElement?>?,
)

data class PhysicalChemicalBlock(
    /** Classificação do laudo atual; ver [LabClassification]. */
    val conformity: String?,
    /** Resultado do laudo atual nas palavras do laboratório. */
    val verdict: String?,
    val columns: List<AnalysisColumn>?,
    val tests: List<PhysicalChemicalTest>?,
    /** Laudos publicados, o atual primeiro. */
    val reports: List<PublishedReport>?,
) {
    fun toPanel(): HealthPanel {
        val dates = columns.orEmpty().map(AnalysisColumn::date)
        val indicators = tests.orEmpty().map { test ->
            // A unidade já faz parte do nome destes ensaios, como em "Teor de Água (ppm m/m)".
            val limit = test.limit.known()
            HealthIndicator(
                key = test.key.orEmpty(), name = test.name.orEmpty(), formula = null, unit = null,
                method = test.method.known(), limit = limit, readings = readings(dates, test.valuesByAnalysis),
                limitAbsence = if (limit == null) LimitAbsence.of(test.limitAbsence) else null,
            )
        }
        return HealthPanel(
            indicators, HIGHLIGHTED_TESTS, knownDate(dates.lastOrNull()),
            LabClassification.of(conformity), verdict.known(), reports.orEmpty(),
        )
    }
}

data class AnalysisColumn(val date: String?)

data class PhysicalChemicalTest(
    val key: String?,
    val name: String?,
    val method: String?,
    val limit: String?,
    val valuesByAnalysis: List<JsonElement?>?,
    /** Por que o ensaio não tem valor-limite; ver [LimitAbsence]. */
    val limitAbsence: String? = null,
)

/** Por que um ensaio físico-químico não tem valor-limite: a norma depende do tipo do óleo. */
enum class LimitAbsence(val code: String) {
    WITHOUT_CRITERION("oil-type-without-criterion"),
    OIL_NOT_INFORMED("oil-type-not-informed"),
    OIL_UNRECOGNIZED("oil-type-unrecognized"),
    ;

    companion object {
        fun of(code: String?): LimitAbsence? = entries.find { it.code == code?.trim() }
    }
}

/** Tipo do óleo isolante, como a API reconheceu o que está no cadastro do equipamento. */
data class OilType(val kind: String?, val reported: String?) {
    val knownKind: OilKind? get() = OilKind.of(kind)

    /** O que o cadastro diz, útil quando a API não reconheceu o tipo. */
    val knownReported: String? get() = reported.known()
}

enum class OilKind(val code: String) {
    MINERAL("mineral"),
    NATURAL_ESTER("natural-ester"),
    SILICONE("silicone"),
    NOT_INFORMED("not-informed"),
    UNRECOGNIZED("unrecognized"),
    ;

    companion object {
        fun of(code: String?): OilKind? = entries.find { it.code == code?.trim() }
    }
}

/** Um laudo publicado para um tipo de análise. */
data class PublishedReport(
    /** Número do laudo, como "LACTEC-04809/2025". */
    val identification: String?,
    val date: String?,
    val title: String?,
    val paragraphs: List<String?>?,
    /** Resultado nas palavras do laboratório, como "Descarga elétrica". */
    val resultLabel: String? = null,
    /** Classificação deste laudo; ver [LabClassification]. */
    val conformity: String? = null,
) {
    val knownIdentification: String? get() = identification.known()

    val classification: LabClassification? get() = LabClassification.of(conformity)

    val verdict: String? get() = resultLabel.known()

    /** Data de emissão, ou `null` quando a fonte não tem. */
    val knownDate: String? get() = knownDate(date)

    val heading: String? get() = title.known()

    val text: String get() = paragraphs.orEmpty().mapNotNull { it?.trim()?.takeIf(String::isNotEmpty) }.joinToString("\n\n")
}

/** Classificação que o laboratório deu ao laudo. O app só a mostra; nunca a calcula. */
enum class LabClassification(val code: String) {
    NORMAL("normal"),
    ALERT("alerta"),
    NON_COMPLIANT("nao-conforme"),
    ;

    companion object {
        /** Código ausente ou desconhecido não vira classificação. */
        fun of(code: String?): LabClassification? = entries.find { it.code == code?.trim() }
    }
}

/** Os resultados de um tipo de análise, prontos para a tela. */
class HealthPanel(
    val indicators: List<HealthIndicator>,
    highlightedKeys: List<String>,
    /** Data da análise mais recente, ou `null` quando a fonte não informa. */
    val date: String?,
    /** Classificação do laudo atual. */
    val classification: LabClassification?,
    /** Resultado do laudo atual, que pode repetir a classificação ou nomear a falha. */
    val verdict: String?,
    /** Laudos publicados, o atual primeiro. */
    reports: List<PublishedReport>,
) {
    /** Os indicadores em destaque que este equipamento tem, na ordem de importância. */
    val highlights: List<HealthIndicator> = highlightedKeys.mapNotNull { key -> indicators.find { it.key == key } }

    /** O laudo atual, ou `null` quando nenhum foi publicado. */
    val report: PublishedReport? = reports.firstOrNull()

    /** Os laudos anteriores ao atual, do mais recente ao mais antigo. */
    val previousReports: List<PublishedReport> = reports.drop(1)

    companion object {
        val EMPTY = HealthPanel(emptyList(), emptyList(), null, null, null, emptyList())
    }
}

/** Um gás ou ensaio com as suas leituras, da mais antiga para a mais recente. */
data class HealthIndicator(
    val key: String,
    val name: String,
    val formula: String?,
    val unit: String?,
    val method: String?,
    val limit: String?,
    val readings: List<HealthReading>,
    /** Por que não há [limit], quando a API explica. */
    val limitAbsence: LimitAbsence? = null,
) {
    val latest: MeasuredValue get() = readings.lastOrNull()?.value ?: MeasuredValue.NotPerformed

    /**
     * Mudança em relação à leitura anterior, ou `null` quando não há com o que comparar. Análises
     * em que este ensaio não foi feito são puladas, e a data diz com qual delas é a comparação.
     */
    val variation: Variation?
        get() {
            val current = latest
            if (current == MeasuredValue.NotPerformed) return null
            val previous = readings.dropLast(1).lastOrNull { it.value != MeasuredValue.NotPerformed } ?: return null
            val before = previous.value
            if (current is MeasuredValue.Quantity && before is MeasuredValue.Quantity) {
                val difference = current.value - before.value
                return if (difference.signum() == 0) Variation.Unchanged(previous.date) else Variation.Difference(difference, previous.date)
            }
            return if (current == before) Variation.Unchanged(previous.date) else Variation.Replaced(before, previous.date)
        }
}

data class HealthReading(val date: String?, val value: MeasuredValue)

/**
 * O resultado de um ensaio. "Não detectado" é uma medição; "não realizado" é a falta dela, e a tela
 * nunca pode trocar um pelo outro nem tratar qualquer dos dois como zero.
 */
sealed interface MeasuredValue {
    data class Quantity(val value: BigDecimal) : MeasuredValue

    /** Resultado que o laboratório escreveu como texto, como "0,01%". */
    data class Text(val text: String) : MeasuredValue
    data object NotDetected : MeasuredValue
    data object NotPerformed : MeasuredValue
}

/** Mudança desde a leitura de [date]. Não diz se é boa ou ruim: isso depende do ensaio. */
sealed interface Variation {
    val date: String?

    data class Difference(val amount: BigDecimal, override val date: String?) : Variation
    data class Unchanged(override val date: String?) : Variation

    /** As duas leituras não são números, então só dá para mostrar a anterior. */
    data class Replaced(val previous: MeasuredValue, override val date: String?) : Variation
}

/** Casa cada resultado com a sua análise pela posição; resultado que falta é ensaio não realizado. */
private fun readings(dates: List<String?>, results: List<JsonElement?>?): List<HealthReading> =
    dates.mapIndexed { index, date -> HealthReading(knownDate(date), measuredValue(results?.getOrNull(index))) }

/** A API envia um número, "ND", o texto do laboratório ou nulo. */
internal fun measuredValue(result: JsonElement?): MeasuredValue {
    val primitive = result as? JsonPrimitive ?: return MeasuredValue.NotPerformed
    if (primitive.isNumber) return MeasuredValue.Quantity(primitive.asBigDecimal)
    return when (val text = primitive.asString.trim()) {
        "" -> MeasuredValue.NotPerformed
        "ND" -> MeasuredValue.NotDetected
        else -> MeasuredValue.Text(text)
    }
}

/** A API usa vazio ou "-" para o que o laboratório não cadastrou. */
private fun String?.known(): String? = this?.trim()?.takeIf { it.isNotEmpty() && it != "-" }

private const val GAS_UNIT = "ppm"
private val HIGHLIGHTED_GASES = listOf("combustiveis", "h2", "c2h2")
private val HIGHLIGHTED_TESTS = listOf("rigidez", "agua", "neutralizacao")
