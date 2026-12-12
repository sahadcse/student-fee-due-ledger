namespace Ledger.Domain.Exceptions;

/// <summary>Business rule violation. Maps to HTTP 422 Unprocessable Entity.</summary>
public class DomainValidationException(string message) : Exception(message);

/// <summary>State/uniqueness/concurrency conflict. Maps to HTTP 409 Conflict.</summary>
public class DomainConflictException(string message) : Exception(message);

/// <summary>Requested entity does not exist. Maps to HTTP 404 Not Found.</summary>
public class EntityNotFoundException(string message) : Exception(message)
{
    public EntityNotFoundException(string entityName, object id)
        : this($"{entityName} '{id}' was not found.")
    {
    }
}
