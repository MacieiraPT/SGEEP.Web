using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace SGEEP.Web.Services
{
    /// <summary>
    /// Mantém a conta <see cref="IdentityUser"/> sincronizada com as entidades de
    /// domínio (<c>Aluno</c>, <c>Professor</c>, <c>Empresa</c>): email/username,
    /// bloqueio permanente com invalidação de sessão (security stamp), execução
    /// transacional (em bases de dados relacionais) e rollback compensatório.
    /// </summary>
    public class ContaIdentityService
    {
        // Qualquer lockout superior a 100 anos no futuro representa desativação administrativa
        // (em oposição ao bloqueio temporário de 15 min por tentativas falhadas de login).
        private static readonly DateTimeOffset LimiarDesativacaoPermanente = DateTimeOffset.MaxValue.AddYears(-100);

        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<ContaIdentityService> _logger;

        public ContaIdentityService(
            UserManager<IdentityUser> userManager,
            ILogger<ContaIdentityService> logger)
        {
            _userManager = userManager;
            _logger = logger;
        }

        public static bool EstaDesativadaPermanentemente(IdentityUser user) =>
            user.LockoutEnd.HasValue && user.LockoutEnd.Value >= LimiarDesativacaoPermanente;

        /// <summary>
        /// Executa uma operação combinada Identity + domínio dentro de uma transação
        /// quando o provider é relacional (PostgreSQL). Em EF Core InMemory (testes)
        /// executa diretamente porque transações não são suportadas pelo provider.
        /// </summary>
        public static async Task<bool> ExecutarEmTransacaoAsync(DbContext db, Func<Task<bool>> operacao)
        {
            if (!db.Database.IsRelational())
                return await operacao();

            await using var tx = await db.Database.BeginTransactionAsync();
            try
            {
                var sucesso = await operacao();
                if (sucesso)
                    await tx.CommitAsync();
                else
                    await tx.RollbackAsync();
                return sucesso;
            }
            catch
            {
                await tx.RollbackAsync();
                throw;
            }
        }

        public async Task<(bool Sucesso, string? ErroEmail, string? ErroGeral)> SincronizarAsync(
            string? userId,
            string novoEmail,
            bool ativo)
        {
            if (string.IsNullOrEmpty(userId))
                return (true, null, null);

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
                return (true, null, null);

            var emailAlterado = !string.Equals(user.Email, novoEmail, StringComparison.OrdinalIgnoreCase);
            if (emailAlterado)
            {
                var existente = await _userManager.FindByEmailAsync(novoEmail);
                if (existente != null && existente.Id != user.Id)
                    return (false, "Já existe uma conta com este email.", null);

                var resEmail = await _userManager.SetEmailAsync(user, novoEmail);
                if (!resEmail.Succeeded)
                    return (false, null, string.Join("; ", resEmail.Errors.Select(e => e.Description)));

                var resUserName = await _userManager.SetUserNameAsync(user, novoEmail);
                if (!resUserName.Succeeded)
                    return (false, null, string.Join("; ", resUserName.Errors.Select(e => e.Description)));

                user.EmailConfirmed = true;
                var resUpdate = await _userManager.UpdateAsync(user);
                if (!resUpdate.Succeeded)
                    return (false, null, string.Join("; ", resUpdate.Errors.Select(e => e.Description)));

                await _userManager.UpdateSecurityStampAsync(user);
            }

            if (!ativo && !EstaDesativadaPermanentemente(user))
            {
                await BloquearContaInternoAsync(user);
            }
            else if (ativo && EstaDesativadaPermanentemente(user))
            {
                await _userManager.SetLockoutEndDateAsync(user, null);
                await _userManager.ResetAccessFailedCountAsync(user);
            }

            return (true, null, null);
        }

        public async Task BloquearContaAsync(string? userId)
        {
            if (string.IsNullOrEmpty(userId)) return;
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) return;
            await BloquearContaInternoAsync(user);
        }

        private async Task BloquearContaInternoAsync(IdentityUser user)
        {
            await _userManager.SetLockoutEnabledAsync(user, true);
            await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
            await _userManager.UpdateSecurityStampAsync(user);
        }

        public async Task ApagarSeguroAsync(IdentityUser user)
        {
            try
            {
                await _userManager.DeleteAsync(user);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falha ao remover conta Identity órfã {UserId} após erro de gravação.", user.Id);
            }
        }
    }
}
