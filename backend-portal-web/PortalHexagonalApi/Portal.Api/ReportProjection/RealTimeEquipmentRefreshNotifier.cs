using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Portal.Api.LabResults;
using Portal.Api.RealTime;
using Portal.Application.ReportProjection;
using Portal.Application.ReportProjection.Ports.Outbound;

namespace Portal.Api.ReportProjection;

public sealed class RealTimeEquipmentRefreshNotifier : IEquipmentRefreshNotifier
{
    public const string EquipmentRefreshedEventName = "equipamento.atualizado";
    public const string ProgressEventName = "carga.progresso";
    public const string FinishedEventName = "carga.concluida";

    private readonly InMemoryRealTimeChannel _channel;
    private readonly JsonSerializerOptions _json;

    public RealTimeEquipmentRefreshNotifier(InMemoryRealTimeChannel channel, IOptions<JsonOptions> json)
    {
        _channel = channel;
        _json = json.Value.JsonSerializerOptions;
    }

    public void EquipmentRefreshed(EquipmentRefreshedNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);

        _channel.Publish(
            EquipmentRefreshedEventName,
            JsonSerializer.Serialize(
                new EquipmentRefreshedEvent
                {
                    Id = OpaqueIdentifier.Encode(notice.EquipmentKey),
                    Previous = notice.Previous is OverallStatus previous ? OverallStatusText.Of(previous) : null,
                    Current = notice.Status is null ? null : OverallStatusText.Of(notice.Status.Overall),
                    Row = notice.Status is null ? null : EquipmentResponse.FromStatus(notice.Status),
                    Failed = notice.Failed
                },
                _json),
            notice.UserKeys,
            notice.Cnpjs);
    }

    public void Advanced(string userKey, RefreshProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);

        _channel.Publish(
            ProgressEventName,
            JsonSerializer.Serialize(EquipmentSyncResponse.From(progress), _json),
            new HashSet<string>(StringComparer.Ordinal) { userKey });
    }

    public void Finished(string userKey, LoadFinishedNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);

        _channel.Publish(
            FinishedEventName,
            JsonSerializer.Serialize(
                new LoadFinishedEvent
                {
                    Status = notice.Status,
                    At = DateTime.SpecifyKind(notice.At, DateTimeKind.Utc),
                    Done = notice.Done,
                    Total = notice.Total,
                    ReportsRead = notice.ReportsRead
                },
                _json),
            new HashSet<string>(StringComparer.Ordinal) { userKey });
    }
}
