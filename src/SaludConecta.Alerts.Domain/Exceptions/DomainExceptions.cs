namespace SaludConecta.Alerts.Domain.Exceptions;

public class DomainValidationException : Exception
{
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public DomainValidationException(string message, IDictionary<string, string[]>? errors = null)
        : base(message)
    {
        Errors = errors is not null
            ? new Dictionary<string, string[]>(errors)
            : new Dictionary<string, string[]>();
    }
}

public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
}

public class ForbiddenException : Exception
{
    public ForbiddenException(string message) : base(message) { }
}

public class ServiceUnavailableException : Exception
{
    public ServiceUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
