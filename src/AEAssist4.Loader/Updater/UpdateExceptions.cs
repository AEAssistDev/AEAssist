using System;

namespace AEAssist4.Loader.Updater;

internal class UpdateException : Exception
{
    public UpdateException(string message)
        : base(message)
    {
    }

    public UpdateException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

internal sealed class UpdateHttpException : UpdateException
{
    public UpdateHttpException(int statusCode, string message, Exception? innerException = null)
        : base(message, innerException ?? new InvalidOperationException(message))
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }
}

internal sealed class UpdateHashMismatchException : UpdateException
{
    public UpdateHashMismatchException(string message)
        : base(message)
    {
    }
}

internal sealed class UpdatePathConflictException : UpdateException
{
    public UpdatePathConflictException(string message)
        : base(message)
    {
    }
}
