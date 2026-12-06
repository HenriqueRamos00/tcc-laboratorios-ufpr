namespace Portal.Application.ReportProjection.Exceptions;

public sealed class EquipmentRefreshQueueFullException : Exception
{
    public EquipmentRefreshQueueFullException()
        : base("A fila de atualização dos equipamentos está cheia.")
    {
    }
}
