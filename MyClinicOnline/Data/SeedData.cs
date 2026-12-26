using MyClinicOnline.Models;
using BCrypt.Net;

namespace MyClinicOnline.Data
{
    public static class SeedData
    {
        public static void Initialize(MyClinicOnlineContext context)
        {
            // 1) Seed Cities (if missing)
            if (!context.Cities.Any())
            {
                context.Cities.AddRange(
                    new City { Name = "Sofia" },
                    new City { Name = "Plovdiv" },
                    new City { Name = "Varna" },
                    new City { Name = "Burgas" }
                );
                context.SaveChanges();
            }

            // 2) Seed Specialties (if missing)
            if (!context.Specialties.Any())
            {
                context.Specialties.AddRange(
                    new Specialty { Name = "Cardiology" },
                    new Specialty { Name = "Dermatology" },
                    new Specialty { Name = "Pediatrics" },
                    new Specialty { Name = "Orthopedics" },
                    new Specialty { Name = "Neurology" }
                );
                context.SaveChanges();
            }

            // 3) Add the demo doctors only to a database that has no doctors yet.
            // Doctors, cities or specialties the admin deletes later must not come back or stop the site.
            if (!context.Doctors.Any())
            {
                City GetCity(string name) =>
                    context.Cities.FirstOrDefault(c => c.Name == name) ?? new City { Name = name };

                Specialty GetSpecialty(string name) =>
                    context.Specialties.FirstOrDefault(s => s.Name == name) ?? new Specialty { Name = name };

                void AddDemoDoctor(string fullName, bool worksWithNhif, string city, string specialty)
                {
                    context.Doctors.Add(new Doctor
                    {
                        FullName = fullName,
                        Email = "",    // demo doctors have no login
                        Password = "",
                        WorksWithNhif = worksWithNhif,
                        IsApproved = true,
                        City = GetCity(city),
                        Specialties = { new DoctorSpecialty { Specialty = GetSpecialty(specialty) } }
                    });
                    context.SaveChanges();
                }

                AddDemoDoctor("Dr. Maria Petrova", true, "Sofia", "Cardiology");
                AddDemoDoctor("Dr. Ivan Dimitrov", false, "Sofia", "Dermatology");
                AddDemoDoctor("Dr. Georgi Stoyanov", true, "Plovdiv", "Pediatrics");
                AddDemoDoctor("Dr. Elena Nikolova", true, "Varna", "Orthopedics");
                AddDemoDoctor("Dr. Petar Kolev", false, "Plovdiv", "Neurology");
                AddDemoDoctor("Dr. Daniela Hristova", true, "Burgas", "Dermatology");
                AddDemoDoctor("Dr. Stefan Marinov", false, "Varna", "Cardiology");
                AddDemoDoctor("Dr. Nikolay Andreev", true, "Sofia", "Neurology");
                AddDemoDoctor("Dr. Ralitsa Georgieva", true, "Plovdiv", "Pediatrics");
                AddDemoDoctor("Dr. Hristo Petkov", false, "Burgas", "Orthopedics");
            }

            // Fix existing admin OR create if missing
            var existingAdmin = context.Users.FirstOrDefault(u => u.Email == "admin@myclinic.com");
            if (existingAdmin != null)
            {
                bool needsSave = false;

                if (!existingAdmin.IsAdmin)
                {
                    existingAdmin.IsAdmin = true;
                    needsSave = true;
                }

                // Migrate plain-text password to hash
                if (!existingAdmin.Password.StartsWith("$2"))
                {
                    existingAdmin.Password = BCrypt.Net.BCrypt.HashPassword(existingAdmin.Password);
                    needsSave = true;
                }

                if (needsSave) context.SaveChanges();

                // Delete any duplicate admin accounts
                var duplicates = context.Users
                    .Where(u => u.Email == "admin@myclinic.com" && u.Id != existingAdmin.Id)
                    .ToList();
                if (duplicates.Any())
                {
                    context.Users.RemoveRange(duplicates);
                    context.SaveChanges();
                }
            }
            else
            {
                context.Users.Add(new User
                {
                    FirstName = "Admin",
                    LastName = "MyClinic",
                    Email = "admin@myclinic.com",
                    Password = BCrypt.Net.BCrypt.HashPassword("Admin123!"),
                    Phone = "0000000000",
                    Region = "Sofia",
                    DateOfBirth = new DateTime(1990, 1, 1),
                    Gender = "Other",
                    IsAdmin = true
                });
                context.SaveChanges();
            }

            // Migrate any remaining plain-text user passwords
            var usersWithPlainPasswords = context.Users
                .Where(u => !u.Password.StartsWith("$2"))
                .ToList();

            foreach (var u in usersWithPlainPasswords)
                u.Password = BCrypt.Net.BCrypt.HashPassword(u.Password);

            if (usersWithPlainPasswords.Any())
                context.SaveChanges();

            // Migrate any remaining plain-text doctor passwords
            var doctorsWithPlainPasswords = context.Doctors
                .Where(d => d.Password != null && d.Password != "" && !d.Password.StartsWith("$2"))
                .ToList();

            foreach (var d in doctorsWithPlainPasswords)
                d.Password = BCrypt.Net.BCrypt.HashPassword(d.Password);

            if (doctorsWithPlainPasswords.Any())
                context.SaveChanges();
        }
    }
}
