using System.Security.Claims;
using MyClinicOnline.Models;

namespace MyClinicOnline.Services
{
    /// <summary>
    /// Decides who may open or change an appointment.
    /// Doctors and patients live in separate tables, so the same UserId can belong
    /// to one doctor AND one patient. The role must always be checked together with the id.
    /// </summary>
    public static class AppointmentAccess
    {
        public static int? GetUserId(this ClaimsPrincipal user) =>
            int.TryParse(user.FindFirst("UserId")?.Value, out var id) ? id : null;

        public static bool IsPatientOf(this ClaimsPrincipal user, Appointment appointment) =>
            !user.IsInRole("Doctor") && user.GetUserId() == appointment.UserId;

        public static bool IsDoctorOf(this ClaimsPrincipal user, Appointment appointment) =>
            user.IsInRole("Doctor") && user.GetUserId() == appointment.DoctorId;

        public static bool IsParticipantOf(this ClaimsPrincipal user, Appointment appointment) =>
            user.IsPatientOf(appointment) || user.IsDoctorOf(appointment);
    }
}
