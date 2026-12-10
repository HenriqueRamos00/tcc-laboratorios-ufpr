namespace Portal.Application.ReportProjection.Ports.Outbound;

public interface IEquipmentRefreshNotifier
{
    void EquipmentRefreshed(EquipmentRefreshedNotice notice);

    void Advanced(string userKey, RefreshProgress progress);

    void Finished(string userKey, LoadFinishedNotice notice);
}
