namespace ExamDuty.Core.Common;

/// <summary>Represents a successful service value or a readable expected failure.</summary>
public sealed class ServiceResult<T>
{
    private ServiceResult(T? value, ServiceError? error)
    {
        Value = value;
        Error = error;
    }

    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public ServiceError? Error { get; }

    public static ServiceResult<T> Success(T value) => new(value, null);

    public static ServiceResult<T> Failure(string code, string message) =>
        new(default, new ServiceError(code, message));
}
