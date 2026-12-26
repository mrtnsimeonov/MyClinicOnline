using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MyClinicOnline.Data;
using MyClinicOnline.Models;
using MyClinicOnline.ViewModels;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using MyClinicOnline.Services;
using BCrypt.Net;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Cryptography;

namespace MyClinicOnline.Controllers
{
    public class AccountController : Controller
    {
        private readonly MyClinicOnlineContext _context;
        private readonly IEmailService _emailService;

        public AccountController(MyClinicOnlineContext context, IEmailService emailService)
        {
            _context = context;
            _emailService = emailService;
        }

        [HttpGet]
        public IActionResult Register() => View();

        [HttpPost]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (ModelState.IsValid)
            {
                try
                {
                    var user = new User
                    {
                        FirstName = model.FirstName,
                        LastName = model.LastName,
                        Email = model.Email,
                        Password = BCrypt.Net.BCrypt.HashPassword(model.Password),
                        Phone = model.Phone,
                        Region = model.Region,
                        DateOfBirth = model.DateOfBirth,
                        Gender = model.Gender
                    };

                    _context.Users.Add(user);
                    await _context.SaveChangesAsync();

                    await _emailService.SendEmailAsync(user.Email, "Успешно регистриране в MyClinicOnline", "Здравейте, успешно се регистрирахте в MyClinicOnline!");

                    return RedirectToAction("Login");
                }
                catch (Exception ex)
                {
                    return Content($"Грешка: {ex.Message} --- {ex.InnerException?.Message}");
                }
            }
            return View(model);
        }

        [HttpGet]
        public async Task<IActionResult> RegisterDoctor()
        {
            ViewBag.Cities = await _context.Cities.OrderBy(c => c.Name).ToListAsync();
            ViewBag.Specialties = await _context.Specialties.OrderBy(s => s.Name).ToListAsync();
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> RegisterDoctor(RegisterDoctorViewModel model)
        {
            if (ModelState.IsValid)
            {
                try
                {
                    var doctor = new Doctor
                    {
                        FullName = model.FullName,
                        Email = model.Email,
                        Password = BCrypt.Net.BCrypt.HashPassword(model.Password),
                        WorksWithNhif = model.WorksWithNhif,
                        CityId = model.CityId
                    };

                    _context.Doctors.Add(doctor);
                    await _context.SaveChangesAsync();

                    if (model.SelectedSpecialtyIds != null && model.SelectedSpecialtyIds.Any())
                    {
                        foreach (var specId in model.SelectedSpecialtyIds)
                        {
                            var doctorSpecialty = new DoctorSpecialty
                            {
                                DoctorId = doctor.Id,
                                SpecialtyId = specId
                            };
                            _context.DoctorSpecialties.Add(doctorSpecialty);
                        }
                        await _context.SaveChangesAsync();
                    }

                    string subject = "Successfully Registered - MyClinicOnline";
                    string body = $@"Dear Dr. {doctor.FullName},
Thank you for registering on MyClinicOnline.
Your account is currently under review. You will receive a confirmation email once approved by our admin team.";

                    await _emailService.SendEmailAsync(doctor.Email, subject, body);

                    await _emailService.SendEmailAsync(
                        "admin@myclinic.com",
                        "New doctor registration pending approval",
                        $"Dr. {doctor.FullName} ({doctor.Email}) has registered and is awaiting your approval.");

                    return RedirectToAction("Index", "Home");
                }
                catch (Exception ex)
                {
                    ModelState.AddModelError("", "An error occurred while saving. Please try again.");
                    System.Diagnostics.Debug.WriteLine("Registration Error: " + ex.Message);
                }
            }

            ViewBag.Cities = await _context.Cities.OrderBy(c => c.Name).ToListAsync();
            ViewBag.Specialties = await _context.Specialties.OrderBy(s => s.Name).ToListAsync();
            return View(model);
        }

        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            ViewBag.ReturnUrl = returnUrl;
            return View();
        }

        [HttpPost]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(string email, string password, string? returnUrl = null)
        {
            ViewBag.ReturnUrl = returnUrl;

            // 1. Check users (patients + admin)
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == email);
            if (user != null)
            {
                if (user.LockoutUntil.HasValue && user.LockoutUntil > DateTime.UtcNow)
                {
                    var remaining = (int)Math.Ceiling((user.LockoutUntil.Value - DateTime.UtcNow).TotalMinutes);
                    ViewBag.Error = $"Акаунтът е заключен. Опитайте отново след {remaining} минути.";
                    return View();
                }

                if (VerifyPassword(password, user.Password))
                {
                    user.FailedLoginAttempts = 0;
                    user.LockoutUntil = null;
                    await _context.SaveChangesAsync();

                    if (user.IsAdmin)
                    {
                        await SignInUser(user.Email, "AD", "Admin", user.Id);
                        return RedirectToAction("Dashboard", "Admin");
                    }

                    string initials = $"{user.FirstName[0]}{user.LastName[0]}".ToUpper();
                    await SignInUser(user.Email, initials, "Patient", user.Id);
                    return RedirectAfterLogin(returnUrl);
                }

                user.FailedLoginAttempts++;
                if (user.FailedLoginAttempts >= 5)
                {
                    user.LockoutUntil = DateTime.UtcNow.AddMinutes(15);
                    user.FailedLoginAttempts = 0;
                    await _context.SaveChangesAsync();
                    ViewBag.Error = "Твърде много грешни опити. Акаунтът е заключен за 15 минути.";
                    return View();
                }
                await _context.SaveChangesAsync();
            }

            // 2. Check doctors
            var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.Email == email);
            if (doctor != null && !string.IsNullOrEmpty(doctor.Password))
            {
                if (doctor.LockoutUntil.HasValue && doctor.LockoutUntil > DateTime.UtcNow)
                {
                    var remaining = (int)Math.Ceiling((doctor.LockoutUntil.Value - DateTime.UtcNow).TotalMinutes);
                    ViewBag.Error = $"Акаунтът е заключен. Опитайте отново след {remaining} минути.";
                    return View();
                }

                if (VerifyPassword(password, doctor.Password))
                {
                    doctor.FailedLoginAttempts = 0;
                    doctor.LockoutUntil = null;
                    await _context.SaveChangesAsync();

                    if (!doctor.IsApproved)
                    {
                        ViewBag.Error = "Your account is pending admin approval. You will be notified by email.";
                        return View();
                    }

                    var names = doctor.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    string initials = names.Length > 1 ? $"{names[0][0]}{names[1][0]}" : $"{names[0][0]}";
                    await SignInUser(doctor.Email, initials.ToUpper(), "Doctor", doctor.Id);
                    return RedirectAfterLogin(returnUrl);
                }

                doctor.FailedLoginAttempts++;
                if (doctor.FailedLoginAttempts >= 5)
                {
                    doctor.LockoutUntil = DateTime.UtcNow.AddMinutes(15);
                    doctor.FailedLoginAttempts = 0;
                    await _context.SaveChangesAsync();
                    ViewBag.Error = "Твърде много грешни опити. Акаунтът е заключен за 15 минути.";
                    return View();
                }
                await _context.SaveChangesAsync();
            }

            ViewBag.Error = "Грешен имейл или парола";
            return View();
        }

        [HttpGet]
        public IActionResult ForgotPassword() => View();

        [HttpPost]
        public async Task<IActionResult> ForgotPassword(string email)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var expiry = DateTime.UtcNow.AddHours(1);

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == email);
            if (user != null)
            {
                user.PasswordResetToken = token;
                user.PasswordResetExpiry = expiry;
                await _context.SaveChangesAsync();
                var link = Url.Action("ResetPassword", "Account", new { token, email }, Request.Scheme);
                await _emailService.SendEmailAsync(email, "Възстановяване на парола – MyClinicOnline",
                    $"Здравейте,\n\nНатиснете линка по-долу за да нулирате паролата си:\n{link}\n\nЛинкът е валиден 1 час.\n\nАко не сте поискали смяна на парола, игнорирайте този имейл.");
            }
            else
            {
                var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.Email == email);
                if (doctor != null)
                {
                    doctor.PasswordResetToken = token;
                    doctor.PasswordResetExpiry = expiry;
                    await _context.SaveChangesAsync();
                    var link = Url.Action("ResetPassword", "Account", new { token, email }, Request.Scheme);
                    await _emailService.SendEmailAsync(email, "Възстановяване на парола – MyClinicOnline",
                        $"Д-р {doctor.FullName},\n\nНатиснете линка по-долу за да нулирате паролата си:\n{link}\n\nЛинкът е валиден 1 час.\n\nАко не сте поискали смяна на парола, игнорирайте този имейл.");
                }
            }

            ViewBag.Message = "Ако имейлът съществува в системата, ще получите линк за нулиране на паролата.";
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> ResetPassword(string token, string email)
        {
            bool valid = await TokenIsValid(token, email);
            if (!valid)
            {
                ViewBag.Error = "Линкът е невалиден или е изтекъл.";
                return View("ForgotPassword");
            }
            ViewBag.Token = token;
            ViewBag.Email = email;
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> ResetPassword(string token, string email, string newPassword, string confirmPassword)
        {
            if (newPassword != confirmPassword)
            {
                ViewBag.Token = token;
                ViewBag.Email = email;
                ViewBag.Error = "Паролите не съвпадат.";
                return View();
            }
            if (newPassword.Length < 6)
            {
                ViewBag.Token = token;
                ViewBag.Email = email;
                ViewBag.Error = "Паролата трябва да е поне 6 символа.";
                return View();
            }

            var hashed = BCrypt.Net.BCrypt.HashPassword(newPassword);

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == email && u.PasswordResetToken == token);
            if (user != null && user.PasswordResetExpiry > DateTime.UtcNow)
            {
                user.Password = hashed;
                user.PasswordResetToken = null;
                user.PasswordResetExpiry = null;
                user.FailedLoginAttempts = 0;
                user.LockoutUntil = null;
                await _context.SaveChangesAsync();
                TempData["LoginMessage"] = "Паролата е успешно променена. Можете да влезете.";
                return RedirectToAction("Login");
            }

            var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.Email == email && d.PasswordResetToken == token);
            if (doctor != null && doctor.PasswordResetExpiry > DateTime.UtcNow)
            {
                doctor.Password = hashed;
                doctor.PasswordResetToken = null;
                doctor.PasswordResetExpiry = null;
                doctor.FailedLoginAttempts = 0;
                doctor.LockoutUntil = null;
                await _context.SaveChangesAsync();
                TempData["LoginMessage"] = "Паролата е успешно променена. Можете да влезете.";
                return RedirectToAction("Login");
            }

            ViewBag.Token = token;
            ViewBag.Email = email;
            ViewBag.Error = "Линкът е невалиден или е изтекъл.";
            return View();
        }

        private async Task<bool> TokenIsValid(string token, string email)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == email && u.PasswordResetToken == token);
            if (user != null && user.PasswordResetExpiry > DateTime.UtcNow) return true;
            var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.Email == email && d.PasswordResetToken == token);
            return doctor != null && doctor.PasswordResetExpiry > DateTime.UtcNow;
        }

        // Continue to the page the user came for (e.g. a meeting link), but never to another site
        private IActionResult RedirectAfterLogin(string? returnUrl)
        {
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);

            return RedirectToAction("Index", "Home");
        }

        private static bool VerifyPassword(string input, string stored)
        {
            try { return BCrypt.Net.BCrypt.Verify(input, stored); }
            catch { return false; }
        }

        private async Task SignInUser(string email, string initials, string role, int id)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, email),
                new Claim(ClaimTypes.Role, role),
                new Claim("Initials", initials),
                new Claim("UserId", id.ToString())
            };

            var identity = new ClaimsIdentity(claims, "MyCookieAuth");
            var principal = new ClaimsPrincipal(identity);

            await HttpContext.SignInAsync("MyCookieAuth", principal);
        }

        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync("MyCookieAuth");
            return RedirectToAction("Index", "Home");
        }
    }
}