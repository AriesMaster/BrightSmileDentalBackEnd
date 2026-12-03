using BrightSmileDEntal.DTOs.Appointment;
using BrightSmileDEntal.Models;
using Microsoft.EntityFrameworkCore;

namespace BrightSmileDEntal.Data
{
    internal static class AppointmentReadModel
    {
        internal static IQueryable<Appointment> AppointmentQuery(ApplicationDbContext context)
        {
            return context.Appointments
                .AsNoTracking()
                .Include(a => a.Patient)
                    .ThenInclude(p => p.Profile)
                .Include(a => a.Doctor)
                    .ThenInclude(d => d.Profile)
                .Include(a => a.Service);
        }

        private static string GetDisplayName(User user)
        {
            if (user.Profile == null)
                return user.Email;

            var name = string.Join(" ",
                new[]
                {
                    user.Profile.FirstName,
                    user.Profile.LastName
                }.Where(n => !string.IsNullOrWhiteSpace(n)));

            return string.IsNullOrWhiteSpace(name)
                ? user.Email
                : name;
        }

        internal static AppointmentDto MapToDto(
            Appointment appointment)
        {
            return new AppointmentDto
            {
                Id = appointment.Id,
                PatientId = appointment.PatientId,
                PatientName = GetDisplayName(
                    appointment.Patient),
                DoctorId = appointment.DoctorId,
                DoctorName = GetDisplayName(
                    appointment.Doctor),
                ServiceId = appointment.ServiceId,
                ServiceName = appointment.Service.Name,
                ServicePrice = appointment.Service.Price,
                AppointmentDate = appointment.AppointmentDate,
                Status = appointment.Status,
                AdditionalInfo = appointment.AdditionalInfo
            };
        }
    }
}
