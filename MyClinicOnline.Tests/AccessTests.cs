using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using MyClinicOnline.Controllers;
using MyClinicOnline.Data;
using MyClinicOnline.Models;
using MyClinicOnline.Services;

namespace MyClinicOnline.Tests
{
    /// <summary>Who may open, change or cancel an appointment.</summary>
    public class AccessTests
    {
        private class NoEmail : IEmailService
        {
            public Task SendEmailAsync(string toEmail, string subject, string body) => Task.CompletedTask;
        }

        private class NoTempData : ITempDataProvider
        {
            public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
            public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
        }

        private class LocalUrls : IUrlHelper
        {
            public ActionContext ActionContext { get; } = new();
            public string? Action(UrlActionContext actionContext) => "/";
            public string? Content(string? contentPath) => contentPath;
            public bool IsLocalUrl(string? url) => url != null && url.StartsWith('/') && !url.StartsWith("//");
            public string? Link(string? routeName, object? values) => "/";
            public string? RouteUrl(UrlRouteContext routeContext) => "/";
        }

        private static MyClinicOnlineContext CreateContext() =>
            new MyClinicOnlineContext(
                new DbContextOptionsBuilder<MyClinicOnlineContext>()
                    .UseInMemoryDatabase(Guid.NewGuid().ToString())
                    .Options);

        private static T As<T>(T controller, string role, int userId) where T : Controller
        {
            var claims = new[] { new Claim(ClaimTypes.Role, role), new Claim("UserId", userId.ToString()) };
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "MyCookieAuth")) };
            controller.ControllerContext = new ControllerContext { HttpContext = http };
            controller.TempData = new TempDataDictionary(http, new NoTempData());
            controller.Url = new LocalUrls();
            return controller;
        }

        // One doctor and one patient who share the same id, plus one booked hour
        private static Appointment Seed(MyClinicOnlineContext context, DateTime? start = null)
        {
            var doctor = new Doctor
            {
                FullName = "Dr. Test", Email = "doc@test.com", Password = "hash",
                IsApproved = true, City = new City { Name = "Sofia" }
            };
            var user = new User
            {
                FirstName = "John", LastName = "Doe", Email = "john@test.com",
                Password = "hash", Phone = "0000", Region = "Sofia",
                DateOfBirth = new DateTime(1990, 1, 1), Gender = "Male"
            };
            context.Doctors.Add(doctor);
            context.Users.Add(user);
            context.SaveChanges();
            Assert.Equal(doctor.Id, user.Id);

            var from = start ?? LocalClock.Now.AddDays(1);
            var slot = new TimeSlot { DoctorId = doctor.Id, StartTime = from, EndTime = from.AddHours(1), IsBooked = true };
            context.TimeSlots.Add(slot);
            context.SaveChanges();

            var appointment = new Appointment
            {
                DoctorId = doctor.Id, UserId = user.Id, TimeSlotId = slot.Id, Status = AppointmentStatus.Confirmed
            };
            context.Appointments.Add(appointment);
            context.SaveChanges();
            return appointment;
        }

        [Fact]
        public async Task Owner_CanOpenRecordSymptomsAndChat()
        {
            using var context = CreateContext();
            var a = Seed(context);

            Assert.IsType<ViewResult>(await As(new AppointmentNoteController(context), "Patient", a.UserId).PatientRecord(a.Id));
            Assert.IsType<ViewResult>(await As(new AppointmentNoteController(context), "Patient", a.UserId).Symptoms(a.Id));
            Assert.IsType<ViewResult>(await As(new MessagesController(context), "Patient", a.UserId).Conversation(a.Id));
        }

        [Fact]
        public async Task OwnDoctor_CanOpenNotesAndChat()
        {
            using var context = CreateContext();
            var a = Seed(context);

            Assert.IsType<ViewResult>(await As(new AppointmentNoteController(context), "Doctor", a.DoctorId).DoctorNotes(a.Id));
            Assert.IsType<ViewResult>(await As(new MessagesController(context), "Doctor", a.DoctorId).Conversation(a.Id));
        }

        [Theory]
        [InlineData("Patient")]
        [InlineData("Doctor")]
        public async Task Stranger_CannotOpenAnything(string role)
        {
            using var context = CreateContext();
            var a = Seed(context);
            var notes = As(new AppointmentNoteController(context), role, 999);
            var chat = As(new MessagesController(context), role, 999);

            Assert.IsType<NotFoundResult>(await notes.PatientRecord(a.Id));
            Assert.IsType<NotFoundResult>(await notes.Symptoms(a.Id));
            Assert.IsType<NotFoundResult>(await notes.DoctorNotes(a.Id));
            Assert.IsType<NotFoundResult>(await chat.Conversation(a.Id));
        }

        [Fact]
        public async Task Stranger_CannotChangeAnything()
        {
            using var context = CreateContext();
            var a = Seed(context);

            await As(new AppointmentNoteController(context), "Patient", 999).Symptoms(a.Id, "x", null, null, null);
            await As(new AppointmentNoteController(context), "Doctor", 999).DoctorNotes(a.Id, "x", null, null, null);
            await As(new MessagesController(context), "Patient", 999).Send(a.Id, "x");
            await As(new BookingController(context), "Patient", 999).CancelAppointment(a.Id);
            await As(new DoctorController(context, new NoEmail()), "Doctor", 999).CancelBooking(a.TimeSlotId);

            Assert.Empty(context.AppointmentNotes);
            Assert.Empty(context.Messages);
            Assert.Single(context.Appointments);
        }

        [Fact]
        public async Task SameId_DoesNotMakeDoctorThePatient()
        {
            using var context = CreateContext();
            var a = Seed(context);

            Assert.IsType<NotFoundResult>(await As(new AppointmentNoteController(context), "Patient", a.UserId).DoctorNotes(a.Id));
            Assert.IsType<NotFoundResult>(await As(new BookingController(context), "Doctor", a.DoctorId).CancelAppointment(a.Id));
            Assert.IsType<RedirectToActionResult>(await As(new BookingController(context), "Doctor", a.DoctorId).MyAppointments());
        }

        [Fact]
        public async Task Doctor_CannotBookAsPatient()
        {
            using var context = CreateContext();
            var a = Seed(context);
            var free = new TimeSlot { DoctorId = a.DoctorId, StartTime = LocalClock.Now.AddDays(2), EndTime = LocalClock.Now.AddDays(2) };
            context.TimeSlots.Add(free);
            context.SaveChanges();

            await As(new CalendarController(context, new NoEmail()), "Doctor", a.DoctorId).Book(free.Id, "Online");

            Assert.False(free.IsBooked);
        }

        [Fact]
        public async Task PastHour_CannotBeBooked()
        {
            using var context = CreateContext();
            var a = Seed(context);
            var past = new TimeSlot { DoctorId = a.DoctorId, StartTime = LocalClock.Now.AddHours(-1), EndTime = LocalClock.Now };
            context.TimeSlots.Add(past);
            context.SaveChanges();

            await As(new CalendarController(context, new NoEmail()), "Patient", a.UserId).Book(past.Id, "InPerson");

            Assert.False(past.IsBooked);
        }

        [Fact]
        public async Task SymptomsAndDoctorNotes_KeepEachOthersFields()
        {
            using var context = CreateContext();
            var a = Seed(context);

            await As(new AppointmentNoteController(context), "Patient", a.UserId).Symptoms(a.Id, "Headache", null, null, null);
            await As(new AppointmentNoteController(context), "Doctor", a.DoctorId).DoctorNotes(a.Id, "Migraine", null, null, null);
            await As(new AppointmentNoteController(context), "Patient", a.UserId).Symptoms(a.Id, "Strong headache", null, null, null);

            var note = context.AppointmentNotes.Single();
            Assert.Equal("Strong headache", note.MainComplaint);
            Assert.Equal("Migraine", note.Diagnosis);
        }

        [Fact]
        public async Task Owner_CanCancelUpcomingVisit_AndHourIsFreed()
        {
            using var context = CreateContext();
            var a = Seed(context);

            await As(new BookingController(context), "Patient", a.UserId).CancelAppointment(a.Id);

            Assert.Empty(context.Appointments);
            Assert.False(context.TimeSlots.Single().IsBooked);
        }

        [Fact]
        public async Task PastVisit_CannotBeCancelled()
        {
            using var context = CreateContext();
            var a = Seed(context, LocalClock.Now.AddDays(-1));

            await As(new BookingController(context), "Patient", a.UserId).CancelAppointment(a.Id);
            await As(new DoctorController(context, new NoEmail()), "Doctor", a.DoctorId).CancelBooking(a.TimeSlotId);

            Assert.Single(context.Appointments);
        }

        [Fact]
        public async Task DeletePatient_FreesTheirHours()
        {
            using var context = CreateContext();
            var a = Seed(context);

            await As(new AdminController(context, new NoEmail()), "Admin", 500).DeletePatient(a.UserId);

            Assert.False(context.TimeSlots.Single().IsBooked);
        }

        [Fact]
        public async Task DeleteCity_IsRefused_WhenItHasDoctors()
        {
            using var context = CreateContext();
            Seed(context);

            await As(new AdminController(context, new NoEmail()), "Admin", 500).DeleteCity(context.Cities.Single().Id);

            Assert.Single(context.Cities);
        }

        [Fact]
        public async Task DoctorSearch_FiltersByCity()
        {
            using var context = CreateContext();
            SeedData.Initialize(context);

            var inSofia = Assert.IsType<ViewResult>(
                await As(new DoctorController(context, new NoEmail()), "Patient", 1).Search("Cardiology", "Sofia"));
            var anywhere = Assert.IsType<ViewResult>(
                await As(new DoctorController(context, new NoEmail()), "Patient", 1).Search("Cardiology", null));

            Assert.Single((IEnumerable<Doctor>)inSofia.Model!);
            Assert.Equal(2, ((IEnumerable<Doctor>)anywhere.Model!).Count());
        }

        [Fact]
        public void SeedData_WorksOnEmptyDatabase_AndDoesNotBringBackDeletedDoctors()
        {
            using var context = CreateContext();
            SeedData.Initialize(context);
            Assert.Equal(10, context.Doctors.Count());

            context.Doctors.Remove(context.Doctors.First());
            context.SaveChanges();
            SeedData.Initialize(context);

            Assert.Equal(9, context.Doctors.Count());
        }
    }
}
