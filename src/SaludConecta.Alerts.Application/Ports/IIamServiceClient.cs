namespace SaludConecta.Alerts.Application.Ports;

public interface IIamServiceClient
{
    Task<string> GetUserFullNameAsync(
        Guid userId,
        string correlationId,
        CancellationToken cancellationToken = default);
}
