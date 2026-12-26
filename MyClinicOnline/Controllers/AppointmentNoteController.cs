using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyClinicOnline.Data;
using MyClinicOnline.Models;
using MyClinicOnline.Services;

namespace MyClinicOnline.Controllers
{
    [Authorize]
    public class AppointmentNoteController : Controller
    {
        private readonly MyClinicOnlineContext _context;

        public AppointmentNoteController(MyClinicOnlineContext context)
        {
            _context = context;
        }

        // ── PATIENT: fill symptom form after booking ──────────────────────
        [HttpGet]
        public async Task<IActionResult> Symptoms(int appointmentId)
        {
            var appointment = await _context.Appointments
                .Include(a => a.Doctor)
                .Include(a => a.TimeSlot)
                .FirstOrDefaultAsync(a => a.Id == appointmentId);

            if (appointment == null || !User.IsPatientOf(appointment)) return NotFound();

            // Check if note already exists
            var existing = await _context.AppointmentNotes
                .FirstOrDefaultAsync(n => n.AppointmentId == appointmentId);

            ViewBag.Appointment = appointment;
            return View(existing ?? new AppointmentNote { AppointmentId = appointmentId });
        }

        // Only the patient's own fields are accepted, so the form can never set a diagnosis.
        [HttpPost]
        public async Task<IActionResult> Symptoms(
            int appointmentId, string? mainComplaint, string? symptoms,
            string? symptomDuration, string? additionalPatientNotes)
        {
            var appointment = await _context.Appointments
                .FirstOrDefaultAsync(a => a.Id == appointmentId);

            if (appointment == null || !User.IsPatientOf(appointment)) return NotFound();

            var note = await GetOrCreateNote(appointmentId);
            note.MainComplaint = mainComplaint;
            note.Symptoms = symptoms;
            note.SymptomDuration = symptomDuration;
            note.AdditionalPatientNotes = additionalPatientNotes;

            await _context.SaveChangesAsync();
            return RedirectToAction("MyAppointments", "Booking");
        }

        // Skip symptom form — patient chose not to fill it
        [HttpGet]
        public IActionResult Skip(int appointmentId)
        {
            return RedirectToAction("MyAppointments", "Booking");
        }

        // ── PATIENT: view their full record for a past appointment ─────────
        [HttpGet]
        public async Task<IActionResult> PatientRecord(int appointmentId)
        {
            var note = await _context.AppointmentNotes
                .Include(n => n.Appointment)
                    .ThenInclude(a => a.Doctor)
                .Include(n => n.Appointment)
                    .ThenInclude(a => a.TimeSlot)
                .FirstOrDefaultAsync(n => n.AppointmentId == appointmentId);

            var appointment = await _context.Appointments
                .Include(a => a.Doctor)
                .Include(a => a.TimeSlot)
                .FirstOrDefaultAsync(a => a.Id == appointmentId);

            if (appointment == null || !User.IsPatientOf(appointment)) return NotFound();

            ViewBag.Appointment = appointment;
            return View(note);
        }

        // ── DOCTOR: view patient symptoms + add medical notes ──────────────
        [HttpGet]
        [Authorize(Roles = "Doctor")]
        public async Task<IActionResult> DoctorNotes(int appointmentId)
        {
            var appointment = await _context.Appointments
                .Include(a => a.User)
                .Include(a => a.TimeSlot)
                .FirstOrDefaultAsync(a => a.Id == appointmentId);

            if (appointment == null || !User.IsDoctorOf(appointment)) return NotFound();

            var note = await _context.AppointmentNotes
                .FirstOrDefaultAsync(n => n.AppointmentId == appointmentId)
                ?? new AppointmentNote { AppointmentId = appointmentId };

            ViewBag.Appointment = appointment;
            return View(note);
        }

        // Only the doctor's own fields are accepted, so the patient's symptoms stay unchanged.
        [HttpPost]
        [Authorize(Roles = "Doctor")]
        public async Task<IActionResult> DoctorNotes(
            int appointmentId, string? diagnosis, string? prescription,
            string? doctorNotes, string? nextSteps)
        {
            var appointment = await _context.Appointments
                .FirstOrDefaultAsync(a => a.Id == appointmentId);

            if (appointment == null || !User.IsDoctorOf(appointment)) return NotFound();

            var note = await GetOrCreateNote(appointmentId);
            note.Diagnosis = diagnosis;
            note.Prescription = prescription;
            note.DoctorNotes = doctorNotes;
            note.NextSteps = nextSteps;
            note.DoctorNotesAddedAt = LocalClock.Now;

            await _context.SaveChangesAsync();
            return RedirectToAction("MyTimeSlots", "Doctor");
        }

        private async Task<AppointmentNote> GetOrCreateNote(int appointmentId)
        {
            var note = await _context.AppointmentNotes
                .FirstOrDefaultAsync(n => n.AppointmentId == appointmentId);

            if (note == null)
            {
                note = new AppointmentNote { AppointmentId = appointmentId };
                _context.AppointmentNotes.Add(note);
            }

            return note;
        }
    }
}
