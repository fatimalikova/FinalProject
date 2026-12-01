using AppointmentAPP.Dtos.UserDtos;
using AppointmentAPP.Exceptions;
using AppointmentAPP.Interfaces;
using AppointmentAPP.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using System.Net;

namespace AppointmentAPP.Services
{
    public interface IPasswordResetService
    {
        Task RequestAsync(string email);
        Task ResetAsync(ResetPasswordDto dto);
    }

    public class PasswordResetService(
        UserManager<AppUser> userManager,
        IEmailService emailService,
        IMemoryCache cache,
        ILogger<PasswordResetService> logger) : IPasswordResetService
    {
        private const string Purpose = "PasswordResetCode";
        private const int MaxAttempts = 5;
        private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(15);

        public async Task RequestAsync(string email)
        {
            email = email.Trim();
            var cooldownKey = $"pwreset:req:{email.ToLowerInvariant()}";

            if (cache.TryGetValue(cooldownKey, out _)) return;
            cache.Set(cooldownKey, true, RequestCooldown);

            var user = await userManager.FindByEmailAsync(email);
            if (user is null) return; 

            var code = await userManager.GenerateUserTokenAsync(
                user, TokenOptions.DefaultEmailProvider, Purpose);

            try
            {
                await emailService.SendEmailAsync(
                    user.Email!,
                    "Şifrə bərpa kodu",
                    $"<h3>Şifrə bərpası</h3>" +
                    $"<p>Salam, <b>{WebUtility.HtmlEncode(user.FullName)}</b>,</p>" +
                    $"<p>Şifrənizi bərpa etmək üçün təsdiq kodunuz:</p>" +
                    $"<p style='font-size:28px;font-weight:700;letter-spacing:6px'>{code}</p>" +
                    $"<p>Kod qısa müddət ərzində etibarlıdır. Bu sorğunu siz etməmisinizsə, məktubu nəzərə almayın.</p>");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Password reset email could not be sent to user {UserId}", user.Id);
            }
        }

        public async Task ResetAsync(ResetPasswordDto dto)
        {
            var email = dto.Email.Trim();
            var attemptKey = $"pwreset:try:{email.ToLowerInvariant()}";
            var attempts = cache.TryGetValue(attemptKey, out int n) ? n : 0;

            if (attempts >= MaxAttempts)
                throw new BadRequestException("Çox sayda uğursuz cəhd. 15 dəqiqə sonra yenidən cəhd edin.");

            var user = await userManager.FindByEmailAsync(email);
            var valid = user is not null &&
                        await userManager.VerifyUserTokenAsync(
                            user, TokenOptions.DefaultEmailProvider, Purpose, dto.Code);

            if (!valid)
            {
                cache.Set(attemptKey, attempts + 1, AttemptWindow);
                throw new BadRequestException("Kod yanlışdır və ya müddəti bitib.");
            }

            var identityToken = await userManager.GeneratePasswordResetTokenAsync(user!);
            var result = await userManager.ResetPasswordAsync(user!, identityToken, dto.NewPassword);

            if (!result.Succeeded)
                throw new BadRequestException(string.Join(" ", result.Errors.Select(e => e.Description)));

            cache.Remove(attemptKey);
        }
    }
}