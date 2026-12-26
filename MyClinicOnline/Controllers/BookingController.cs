using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyClinicOnline.Data;
using MyClinicOnline.Models;
using MyClinicOnline.Services;
using MyClinicOnline.ViewModels;

namespace MyClinicOnline.Controllers
{
    public class BookingController : Controller
    {
        private readonly MyClinicOnlineContext _context;

        public BookingController(MyClinicOnlineContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index()
        {
            var vm = new BookingSearchVm
            {
                Specialties = await _context.Specialties.OrderBy(s => s.Name).ToListAsync(),
                Cities = await _context.Cities.OrderBy(c => c.Name).ToListAsync()
            };
            return View(vm);
        }

        [HttpGet]
        public async Task<IActionResult> Search(int specialtyId, int cityId)
        {
            var doctors = await _context.Doctors
                .Include(d => d.City)
                .Include(d => d.Specialties).ThenInclude(ds => ds.Specialty)
                .Where(d => d.CityId == cityId)
                .Where(d => d.Specialties.Any(ds => ds.SpecialtyId == specialtyId))
                .Where(d => d.IsApproved)  
                .OrderBy(d => d.FullName)
                .ToListAsync();

            var spec = await _context.Specialties.FirstOrDefaultAsync(s => s.Id == specialtyId);
            var city = await _context.Cities.FirstOrDefaultAsync(c => c.Id == cityId);

            ViewBag.Specialty = spec?.Name;
            ViewBag.City = city?.Name;

            return View(doctors);
        }

        // 1. Show Appointments
        public async Task<IActionResult> MyAppointments()
        {
            // Doctor ids and patient ids overlap, so a doctor must never reach the patient query
            if (User.IsInRole("Doctor")) return RedirectToAction("MyTimeSlots", "Doctor");

            var patientId = User.GetUserId();
            if (patientId == null) return RedirectToAction("Login", "Account");

            var appointments = await _context.Appointments
                .Include(a => a.Doctor)
                .Include(a => a.TimeSlot)
                .Where(a => a.UserId == patientId)
                .OrderByDescending(a => a.TimeSlot.StartTime)
                .Select(a => new MyAppointmentViewModel
                {
                    AppointmentId = a.Id,
                    SlotId = a.TimeSlotId,
                    DoctorName = a.Doctor.FullName,
                    DateTime = a.TimeSlot.StartTime,
                    IsPast = a.TimeSlot.StartTime < LocalClock.Now,
                    ConsultationType = a.ConsultationType,
                    MeetingCode = a.MeetingCode
                })
                .ToListAsync();

            return View(appointments);
        }

        // 2. Cancel Appointment
        [Authorize]
        [HttpPost]
        public async Task<IActionResult> CancelAppointment(int appointmentId)
        {
            var appointment = await _context.Appointments
                .Include(a => a.TimeSlot)
                .FirstOrDefaultAsync(a => a.Id == appointmentId);

            if (appointment == null || !User.IsPatientOf(appointment)) return NotFound();

            // Cancelling deletes the notes and chat too, so past visits must stay
            if (appointment.TimeSlot.StartTime > LocalClock.Now)
            {
                appointment.TimeSlot.IsBooked = false; // Make the hour available again!
                _context.Appointments.Remove(appointment);
                await _context.SaveChangesAsync();
            }

            return RedirectToAction("MyAppointments");
        }
    }

    // THIS IS THE CLASS THAT WAS MISSING CAUSING THE ERROR!
    public class BookingSearchVm
    {
        public int SpecialtyId { get; set; }
        public int CityId { get; set; }
        public List<Specialty> Specialties { get; set; } = new();
        public List<City> Cities { get; set; } = new();
    }
}