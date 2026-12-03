using BrightSmileDEntal.Constants;
using BrightSmileDEntal.Data;
using BrightSmileDEntal.DTOs.Appointment;
using BrightSmileDEntal.Models;
using Microsoft.EntityFrameworkCore;
using static BrightSmileDEntal.Services.AppointmentSchedulingPolicy;
using static BrightSmileDEntal.Data.AppointmentReadModel;

namespace BrightSmileDEntal.Services
{
    public class AppointmentService(ApplicationDbContext context)
    {
        private readonly ApplicationDbContext _context = context;

        // The transaction-scoped lock prevents concurrent bookings for the same dentist.
        private async Task LockDentistSchedule(int doctorId)
        {
            // Must be called within an active transaction.
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(48291, {doctorId})");
        }


        private async Task<bool> HasConflict(
            int doctorId,
            DateTime appointmentDate,
            int? excludeAppointmentId = null)
        {
            var appointmentEnd = appointmentDate
                .AddMinutes(AppointmentDurationMinutes);

            var earliestConflictingStart = appointmentDate
                .AddMinutes(-AppointmentDurationMinutes);

            return await _context.Appointments.AnyAsync(a =>
                a.DoctorId == doctorId
                && (a.Status == "Pending"
                    || a.Status == "Confirmed")
                && a.AppointmentDate >
                    earliestConflictingStart
                && a.AppointmentDate < appointmentEnd
                && (!excludeAppointmentId.HasValue
                    || a.Id != excludeAppointmentId.Value));
        }

        internal async Task<AppointmentOperationResult<AppointmentDto>> CreateAppointmentAsync(int? patientId, CreateAppointmentDto dto)
        {
            if (patientId == null)
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.Unauthorized);

            if (!IsValidDate(dto.AppointmentDate))
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.BadRequest, "Appointment date must be a future UTC date within two years.");
            }

            if (!IsWithinOperatingHours(dto.AppointmentDate))
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.BadRequest, "Appointments are available Monday to Friday, " +
                        "09:00 to 17:00 South African time. " +
                        "Please select a 30-minute slot between " +
                        "09:00 and 16:30.");
            }

            var doctorExists = await _context.Users
                .AnyAsync(u =>
                    u.Id == dto.DoctorId
                    && u.Role == UserRoles.Dentist);

            if (!doctorExists)
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.BadRequest, "Selected dentist is invalid.");
            }

            var serviceExists = await _context.Services
                .AnyAsync(s => s.Id == dto.ServiceId);

            if (!serviceExists)
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.BadRequest, "Selected service is invalid.");
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            // Serialize bookings for this dentist.
            await LockDentistSchedule(dto.DoctorId);

            // Recheck availability inside the transaction.
            if (await HasConflict(
                dto.DoctorId,
                dto.AppointmentDate))
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.Conflict, "The dentist already has an appointment during this time.");
            }

            var appointment = new Appointment
            {
                PatientId = patientId.Value,
                DoctorId = dto.DoctorId,
                ServiceId = dto.ServiceId,
                AppointmentDate = dto.AppointmentDate,
                AdditionalInfo = dto.AdditionalInfo?.Trim(),
                Status = "Pending"
            };

            _context.Appointments.Add(appointment);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var created = await AppointmentQuery(_context)
                .FirstAsync(a => a.Id == appointment.Id);

            return AppointmentOperationResult<AppointmentDto>.Success(MapToDto(created));
        }

        internal async Task<AppointmentOperationResult<AppointmentDto>> UpdateAppointmentAsync(int? patientId, int id, UpdateAppointmentDto dto)
        {
            if (patientId == null)
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.Unauthorized);

            if (!IsValidDate(dto.AppointmentDate))
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.BadRequest, "Appointment date must be a future UTC date within two years.");
            }

            if (!IsWithinOperatingHours(dto.AppointmentDate))
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.BadRequest, "Appointments are available Monday to Friday, " +
                        "09:00 to 17:00 South African time. " +
                        "Please select a 30-minute slot between " +
                        "09:00 and 16:30.");
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            var doctorId = await _context.Appointments
                .Where(a => a.Id == id)
                .Select(a => (int?)a.DoctorId)
                .FirstOrDefaultAsync();

            if (doctorId == null)
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.NotFound, "Appointment not found.");
            }

            await LockDentistSchedule(doctorId.Value);

            var appointment = await _context.Appointments
                .FirstOrDefaultAsync(a => a.Id == id);

            if (appointment == null)
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.NotFound, "Appointment not found.");
            }

            if (appointment.PatientId != patientId.Value)
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.Forbidden);

            if (appointment.Status != "Pending")
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.Conflict, "Only pending appointments can be rescheduled.");
            }

            if (await HasConflict(
                appointment.DoctorId,
                dto.AppointmentDate,
                appointment.Id))
            {
                return AppointmentOperationResult<AppointmentDto>.Failure(AppointmentOutcome.Conflict, "The dentist already has an appointment during this time.");
            }

            appointment.AppointmentDate = dto.AppointmentDate;
            appointment.AdditionalInfo =
                dto.AdditionalInfo?.Trim();

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var updated = await AppointmentQuery(_context)
                .FirstAsync(a => a.Id == id);

            return AppointmentOperationResult<AppointmentDto>.Success(MapToDto(updated));
        }

        internal async Task<AppointmentOperationResult<AppointmentStatusChange>> UpdateStatusAsync(int? userId, bool isAdmin, int id, UpdateAppointmentStatusDto dto)
        {
            if (userId == null)
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Unauthorized);

            var status = dto.Status?.Trim();

            if (status != "Confirmed"
                && status != "Completed"
                && status != "Cancelled")
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.BadRequest, "Status must be Confirmed, Completed or Cancelled.");
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            var doctorId = await _context.Appointments
                .Where(a => a.Id == id)
                .Select(a => (int?)a.DoctorId)
                .FirstOrDefaultAsync();

            if (doctorId == null)
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.NotFound, "Appointment not found.");
            }

            await LockDentistSchedule(doctorId.Value);

            var appointment = await _context.Appointments
                .FirstOrDefaultAsync(a => a.Id == id);

            if (appointment == null)
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.NotFound, "Appointment not found.");
            }

            if (!isAdmin
                && appointment.DoctorId != userId.Value)
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Forbidden);
            }

            if (!IsActive(appointment.Status))
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Conflict, "This appointment can no longer be updated.");
            }

            if (status == "Confirmed"
                && appointment.Status != "Pending")
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Conflict, "Only pending appointments can be confirmed.");
            }

            if (status == "Completed"
                && appointment.Status != "Confirmed")
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Conflict, "Only confirmed appointments can be completed.");
            }

            if (status == "Completed"
                && appointment.AppointmentDate > DateTime.UtcNow)
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Conflict, "A future appointment cannot be completed.");
            }

            appointment.Status = status;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return AppointmentOperationResult<AppointmentStatusChange>.Success(new AppointmentStatusChange("Appointment status updated.", appointment.Id, appointment.Status));
        }

        internal async Task<AppointmentOperationResult<AppointmentStatusChange>> CancelAppointmentAsync(int? userId, bool isAdmin, int id)
        {
            if (userId == null)
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Unauthorized);

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            var doctorId = await _context.Appointments
                .Where(a => a.Id == id)
                .Select(a => (int?)a.DoctorId)
                .FirstOrDefaultAsync();

            if (doctorId == null)
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.NotFound, "Appointment not found.");
            }

            await LockDentistSchedule(doctorId.Value);

            var appointment = await _context.Appointments
                .FirstOrDefaultAsync(a => a.Id == id);

            if (appointment == null)
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.NotFound, "Appointment not found.");
            }

            if (!isAdmin
                && appointment.PatientId != userId.Value)
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Forbidden);
            }

            if (!IsActive(appointment.Status))
            {
                return AppointmentOperationResult<AppointmentStatusChange>.Failure(AppointmentOutcome.Conflict, "Only active appointments can be cancelled.");
            }

            appointment.Status = "Cancelled";

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return AppointmentOperationResult<AppointmentStatusChange>.Success(new AppointmentStatusChange("Appointment cancelled successfully.", appointment.Id, appointment.Status));
        }
    }
}
