
using System.Security.Claims;
using BrightSmileDEntal.Constants;
using BrightSmileDEntal.Data;
using BrightSmileDEntal.DTOs.Appointment;
using BrightSmileDEntal.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static BrightSmileDEntal.Services.AppointmentSchedulingPolicy;
using static BrightSmileDEntal.Data.AppointmentReadModel;

namespace BrightSmileDEntal.Controllers
{
    /// <summary>
    /// Manages appointment bookings, availability, and status changes.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class AppointmentsController : ControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly AppointmentService _appointments;

        /// <summary>
        /// Initializes the appointment controller.
        /// </summary>
        /// <param name="context">The database context used to access appointments.</param>
        /// <param name="appointments">Application service for appointment mutations.</param>
        public AppointmentsController(ApplicationDbContext context, AppointmentService appointments)
        {
            _context = context;
            _appointments = appointments;
        }


        private int? CurrentUserId
        {
            get
            {
                var value = User.FindFirstValue(
                    ClaimTypes.NameIdentifier);

                return int.TryParse(value, out var id)
                    ? id
                    : null;
            }
        }

        private bool IsAdmin =>
            User.IsInRole(UserRoles.Admin);



        /// <summary>
        /// Returns all appointments, ordered by appointment date.
        /// </summary>
        /// <remarks>
        /// Accessible to administrators only.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        [ProducesResponseType(typeof(IEnumerable<AppointmentDto>), StatusCodes.Status200OK)]
        [HttpGet]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<ActionResult<IEnumerable<AppointmentDto>>>
            GetAllAppointments()
        {
            var appointments = await AppointmentQuery(_context)
                .OrderBy(a => a.AppointmentDate)
                .ToListAsync();

            return Ok(appointments.Select(MapToDto));
        }


        /// <summary>
        /// Returns appointments belonging to the authenticated patient.
        /// </summary>
        /// <remarks>
        /// Accessible to patients only.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        [ProducesResponseType(typeof(IEnumerable<AppointmentDto>), StatusCodes.Status200OK)]
        [HttpGet("me")]
        [Authorize(Roles = UserRoles.Patient)]
        public async Task<ActionResult<IEnumerable<AppointmentDto>>>
            GetMyAppointments()
        {
            var userId = CurrentUserId;

            if (userId == null)
                return Unauthorized();

            var appointments = await AppointmentQuery(_context)
                .Where(a => a.PatientId == userId.Value)
                .OrderBy(a => a.AppointmentDate)
                .ToListAsync();

            return Ok(appointments.Select(MapToDto));
        }


        /// <summary>
        /// Returns appointments assigned to the authenticated dentist.
        /// </summary>
        /// <remarks>
        /// Accessible to dentists only.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        [ProducesResponseType(typeof(IEnumerable<AppointmentDto>), StatusCodes.Status200OK)]
        [HttpGet("dentist/me")]
        [Authorize(Roles = UserRoles.Dentist)]
        public async Task<ActionResult<IEnumerable<AppointmentDto>>>
            GetDentistAppointments()
        {
            var userId = CurrentUserId;

            if (userId == null)
                return Unauthorized();

            var appointments = await AppointmentQuery(_context)
                .Where(a => a.DoctorId == userId.Value)
                .OrderBy(a => a.AppointmentDate)
                .ToListAsync();

            return Ok(appointments.Select(MapToDto));
        }


        /// <summary>
        /// Returns an appointment by its identifier.
        /// </summary>
        /// <remarks>
        /// Accessible to the assigned patient, dentist, or an administrator.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        /// <response code="404">The requested resource was not found.</response>
        [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status200OK)]
        [HttpGet("{id:int}")]
        public async Task<ActionResult<AppointmentDto>>
            GetAppointment(int id)
        {
            var userId = CurrentUserId;

            if (userId == null)
                return Unauthorized();

            var appointment = await AppointmentQuery(_context)
                .FirstOrDefaultAsync(a => a.Id == id);

            if (appointment == null)
            {
                return NotFound(new
                {
                    message = "Appointment not found."
                });
            }

            if (!IsAdmin
                && appointment.PatientId != userId.Value
                && appointment.DoctorId != userId.Value)
            {
                return Forbid();
            }

            return Ok(MapToDto(appointment));
        }


        /// <summary>
        /// Returns available appointment start times for a dentist on a specified date.
        /// </summary>
        /// <remarks>
        /// Times are returned in South African Standard Time (SAST). The practice operates Monday to Friday, 09:00–17:00, in 30-minute slots. Past and occupied slots are excluded.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="400">The request is invalid.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        /// <response code="404">The requested resource was not found.</response>
        [ProducesResponseType(typeof(IEnumerable<string>), StatusCodes.Status200OK)]
        [HttpGet("availability")]
        [Authorize(Roles = UserRoles.Patient)]
        public async Task<IActionResult> GetAvailableSlots(
            [FromQuery] int doctorId,
            [FromQuery] DateOnly date)
        {
            if (doctorId <= 0)
            {
                return BadRequest(new
                {
                    message = "Please select a valid dentist."
                });
            }

            var doctorExists = await _context.Users
                .AnyAsync(u =>
                    u.Id == doctorId &&
                    u.Role == UserRoles.Dentist);

            if (!doctorExists)
            {
                return NotFound(new
                {
                    message = "Dentist not found."
                });
            }

            var requestedDate =
                date.ToDateTime(TimeOnly.MinValue);

            var todaySast = DateTime.UtcNow
                .Add(SouthAfricaUtcOffset)
                .Date;

            if (requestedDate < todaySast ||
                requestedDate > todaySast.AddYears(2))
            {
                return BadRequest(new
                {
                    message =
                        "Select a date within the next two years."
                });
            }

            // The dental practice is closed on weekends.
            if (date.DayOfWeek == DayOfWeek.Saturday ||
                date.DayOfWeek == DayOfWeek.Sunday)
            {
                return Ok(Array.Empty<string>());
            }

            // Convert the beginning of the SAST day to UTC.
            var dayStartUtc = DateTime.SpecifyKind(
                requestedDate.Subtract(
                    SouthAfricaUtcOffset),
                DateTimeKind.Utc);

            var dayEndUtc = dayStartUtc.AddDays(1);

            // Fetch active appointments for the dentist.
            // Include bookings overlapping the day boundary.
            var existingBookings = await _context.Appointments
                .AsNoTracking()
                .Where(a =>
                    a.DoctorId == doctorId &&
                    (a.Status == "Pending" ||
                     a.Status == "Confirmed") &&
                    a.AppointmentDate >
                        dayStartUtc.AddMinutes(
                            -AppointmentDurationMinutes) &&
                    a.AppointmentDate < dayEndUtc)
                .Select(a => a.AppointmentDate)
                .ToListAsync();

            var availableSlots = new List<string>();
            var nowUtc = DateTime.UtcNow;

            // Generate 09:00, 09:30 ... 16:30.
            for (
                var time = OpeningTime;
                time.Add(TimeSpan.FromMinutes(
                    AppointmentDurationMinutes)) <= ClosingTime;
                time = time.Add(TimeSpan.FromMinutes(
                    AppointmentDurationMinutes))
            )
            {
                // Convert SAST slot to UTC.
                var slotStartUtc = DateTime.SpecifyKind(
                    requestedDate
                        .Add(time)
                        .Subtract(SouthAfricaUtcOffset),
                    DateTimeKind.Utc);

                // Do not return past slots.
                if (slotStartUtc <= nowUtc)
                    continue;

                var slotEndUtc = slotStartUtc.AddMinutes(
                    AppointmentDurationMinutes);

                // Check for overlap with an existing booking.
                var hasConflict = existingBookings.Any(
                    bookedStart =>
                        bookedStart < slotEndUtc &&
                        bookedStart.AddMinutes(
                            AppointmentDurationMinutes) >
                            slotStartUtc);

                if (!hasConflict)
                {
                    availableSlots.Add(
                        time.ToString(@"hh\:mm"));
                }
            }

            return Ok(availableSlots);
        }


        /// <summary>
        /// Creates an appointment for the authenticated patient.
        /// </summary>
        /// <remarks>
        /// The requested UTC date must be within two years and correspond to an available 30-minute slot during operating hours. A transaction-level PostgreSQL advisory lock serializes bookings for the same dentist.
        /// </remarks>
        /// <response code="201">Appointment created.</response>
        /// <response code="400">The request is invalid.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        /// <response code="409">The requested operation conflicts with the current appointment state.</response>
        [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status201Created)]
        [HttpPost]
        [Authorize(Roles = UserRoles.Patient)]
        public async Task<ActionResult<AppointmentDto>>
            CreateAppointment(
                [FromBody] CreateAppointmentDto dto)
        {
            var result = await _appointments.CreateAppointmentAsync(CurrentUserId, dto);
            return result.Outcome == AppointmentOutcome.Success
                ? CreatedAtAction(nameof(GetAppointment), new { id = result.Value!.Id }, result.Value)
                : ToActionResult(result);
        }


        /// <summary>
        /// Reschedules a pending appointment owned by the authenticated patient.
        /// </summary>
        /// <remarks>
        /// The new UTC date must meet operating-hour and availability requirements. Concurrent changes to the dentist's schedule are serialized within a database transaction.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="400">The request is invalid.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        /// <response code="404">The requested resource was not found.</response>
        /// <response code="409">The requested operation conflicts with the current appointment state.</response>
        [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status200OK)]
        [HttpPut("{id:int}")]
        [Authorize(Roles = UserRoles.Patient)]
        public async Task<ActionResult<AppointmentDto>>
            UpdateAppointment(
                int id,
                [FromBody] UpdateAppointmentDto dto)
        {
            return ToActionResult(await _appointments.UpdateAppointmentAsync(CurrentUserId, id, dto));
        }


        /// <summary>
        /// Updates an appointment's status.
        /// </summary>
        /// <remarks>
        /// Dentists may update their own appointments; administrators may update any appointment. Pending appointments can be confirmed, and confirmed appointments can be completed once their start time has passed. Active appointments may be cancelled.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="400">The request is invalid.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        /// <response code="404">The requested resource was not found.</response>
        /// <response code="409">The requested operation conflicts with the current appointment state.</response>
        [HttpPatch("{id:int}/status")]
        [Authorize(Roles =
            UserRoles.Dentist + "," + UserRoles.Admin)]
        public async Task<IActionResult> UpdateStatus(
            int id,
            [FromBody] UpdateAppointmentStatusDto dto)
        {
            return ToActionResult(await _appointments.UpdateStatusAsync(CurrentUserId, IsAdmin, id, dto));
        }


        /// <summary>
        /// Cancels an active appointment.
        /// </summary>
        /// <remarks>
        /// Patients may cancel their own appointments; administrators may cancel any active appointment.
        /// </remarks>
        /// <response code="200">Request completed successfully.</response>
        /// <response code="401">Authentication is required.</response>
        /// <response code="403">Access is forbidden.</response>
        /// <response code="404">The requested resource was not found.</response>
        /// <response code="409">The requested operation conflicts with the current appointment state.</response>
        [HttpPatch("{id:int}/cancel")]
        [Authorize(Roles =
            UserRoles.Patient + "," + UserRoles.Admin)]
        public async Task<IActionResult> CancelAppointment(int id)
        {
            return ToActionResult(await _appointments.CancelAppointmentAsync(CurrentUserId, IsAdmin, id));
        }
        private ActionResult ToActionResult<T>(AppointmentOperationResult<T> result) where T : class
        {
            return result.Outcome switch
            {
                AppointmentOutcome.Success => Ok(result.Value),
                AppointmentOutcome.BadRequest => BadRequest(new { message = result.Message }),
                AppointmentOutcome.NotFound => NotFound(new { message = result.Message }),
                AppointmentOutcome.Conflict => Conflict(new { message = result.Message }),
                AppointmentOutcome.Unauthorized => Unauthorized(),
                AppointmentOutcome.Forbidden => Forbid(),
                _ => throw new InvalidOperationException("Unknown appointment operation outcome.")
            };
        }
    }
}
