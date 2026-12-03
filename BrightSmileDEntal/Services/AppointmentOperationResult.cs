namespace BrightSmileDEntal.Services
{
    internal enum AppointmentOutcome { Success, BadRequest, NotFound, Conflict, Unauthorized, Forbidden }

    internal sealed record AppointmentOperationResult<T>(AppointmentOutcome Outcome, T? Value, string? Message) where T : class
    {
        internal static AppointmentOperationResult<T> Success(T value) => new(AppointmentOutcome.Success, value, null);
        internal static AppointmentOperationResult<T> Failure(AppointmentOutcome outcome, string? message = null) => new(outcome, null, message);
    }

    internal sealed record AppointmentStatusChange(string Message, int Id, string Status);
}
