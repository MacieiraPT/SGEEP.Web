using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SGEEP.Core.Entities;
using SGEEP.Core.Enums;
using SGEEP.Infrastructure.Data;
using SGEEP.Web.Models.ViewModels;
using SGEEP.Web.Services;

namespace SGEEP.Web.Controllers
{
    [Authorize]
    public class RegistoHorasController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly NotificacaoService _notificacaoService;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;

        public RegistoHorasController(
            ApplicationDbContext context,
            UserManager<IdentityUser> userManager,
            NotificacaoService notificacaoService,
            AuditoriaService auditoria,
            IEmailService emailService)
        {
            _context = context;
            _userManager = userManager;
            _notificacaoService = notificacaoService;
            _auditoria = auditoria;
            _emailService = emailService;
        }

        // GET: RegistoHoras?estagioId=5
        public async Task<IActionResult> Index(int estagioId)
        {
            var estagio = await _context.Estagios
                .AsNoTracking()
                .Include(e => e.Aluno)
                .Include(e => e.Empresa)
                .Include(e => e.Professor)
                .FirstOrDefaultAsync(e => e.Id == estagioId);

            if (estagio == null) return NotFound();
            if (!await TemAcesso(estagio)) return Forbid();

            var registos = await _context.RegistoHoras
                .AsNoTracking()
                .Where(r => r.EstagioId == estagioId)
                .OrderByDescending(r => r.Data)
                .ThenByDescending(r => r.Id)
                .ToListAsync();

            ViewBag.Estagio = estagio;
            ViewBag.TotalHorasValidadas = registos
                .Where(r => r.Estado == EstadoHoras.Validado)
                .Sum(r => r.TotalHoras);
            ViewBag.TotalHorasPrevistas = estagio.TotalHorasPrevistas;

            return View(registos);
        }

        // GET: RegistoHoras/Create?estagioId=5
        [Authorize(Roles = "Aluno")]
        public async Task<IActionResult> Create(int estagioId)
        {
            var estagio = await _context.Estagios
                .AsNoTracking()
                .Include(e => e.Aluno)
                .FirstOrDefaultAsync(e => e.Id == estagioId);

            if (estagio == null) return NotFound();
            if (!await TemAcesso(estagio)) return Forbid();

            if (estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível registar horas em estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId });
            }

            return View(new RegistoHorasViewModel { EstagioId = estagioId });
        }

        // POST: RegistoHoras/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Aluno")]
        public async Task<IActionResult> Create(RegistoHorasViewModel vm)
        {
            if (!ModelState.IsValid) return View(vm);

            var estagio = await _context.Estagios.FindAsync(vm.EstagioId);
            if (estagio == null) return NotFound();
            if (!await TemAcesso(estagio)) return Forbid();

            if (estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível registar horas em estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId = vm.EstagioId });
            }

            var dataInicio = DateOnly.FromDateTime(estagio.DataInicio);
            var dataFim = DateOnly.FromDateTime(estagio.DataFim);
            if (vm.Data < dataInicio || vm.Data > dataFim)
            {
                ModelState.AddModelError("Data", $"A data deve estar dentro do período do estágio ({dataInicio:dd/MM/yyyy} a {dataFim:dd/MM/yyyy}).");
                return View(vm);
            }

            if (vm.Data > DateOnly.FromDateTime(DateTime.Today))
            {
                ModelState.AddModelError("Data", "Não é possível registar horas para uma data futura.");
                return View(vm);
            }

            if (vm.HoraSaida <= vm.HoraEntrada)
            {
                ModelState.AddModelError("HoraSaida", "A hora de saída deve ser posterior à hora de entrada.");
                return View(vm);
            }

            var tempoTrabalhado = vm.HoraSaida.ToTimeSpan() - vm.HoraEntrada.ToTimeSpan();
            var tempoPausa = vm.HoraPausa?.ToTimeSpan() ?? TimeSpan.Zero;
            if (tempoPausa >= tempoTrabalhado)
            {
                ModelState.AddModelError("HoraPausa", "A duração da pausa não pode ser igual ou superior ao tempo entre entrada e saída.");
                return View(vm);
            }

            var horasEfetivas = (tempoTrabalhado - tempoPausa).TotalHours;
            if (horasEfetivas > 16)
            {
                ModelState.AddModelError("HoraSaida", "O registo não pode exceder 16 horas diárias.");
                return View(vm);
            }

            // Permite ressubmeter um dia cujo registo anterior foi rejeitado, bloqueando
            // apenas duplicados pendentes ou já validados.
            if (await _context.RegistoHoras.AnyAsync(r =>
                r.EstagioId == vm.EstagioId && r.Data == vm.Data && r.Estado != EstadoHoras.Rejeitado))
            {
                ModelState.AddModelError("Data", "Já existe um registo pendente ou validado para este dia.");
                return View(vm);
            }

            var registo = new RegistoHoras
            {
                EstagioId = vm.EstagioId,
                Data = vm.Data,
                HoraEntrada = vm.HoraEntrada,
                HoraSaida = vm.HoraSaida,
                HoraPausa = vm.HoraPausa,
                Observacoes = vm.Observacoes,
                Estado = EstadoHoras.Pendente
            };

            _context.RegistoHoras.Add(registo);
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Criar", "RegistoHoras", registo.Id, $"Registo de horas criado para {registo.Data:dd/MM/yyyy} (Estágio #{registo.EstagioId})");

            TempData["Sucesso"] = $"Registo de {vm.Data:dd/MM/yyyy} submetido com sucesso!";
            return RedirectToAction(nameof(Index), new { estagioId = vm.EstagioId });
        }

        // POST: RegistoHoras/Validar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Administrador,Professor")]
        public async Task<IActionResult> Validar(int id)
        {
            var registo = await _context.RegistoHoras
                .Include(r => r.Estagio).ThenInclude(e => e.Aluno)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (registo == null) return NotFound();
            if (!await TemAcesso(registo.Estagio)) return Forbid();

            if (registo.Estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível validar horas de estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
            }

            if (registo.Estado != EstadoHoras.Pendente)
            {
                TempData["Erro"] = "Este registo já foi processado.";
                return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
            }

            registo.Estado = EstadoHoras.Validado;
            registo.DataValidacao = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Validar", "RegistoHoras", registo.Id, $"Registo de horas de {registo.Data:dd/MM/yyyy} validado (Estágio #{registo.EstagioId})");

            var aluno = registo.Estagio.Aluno;
            if (!string.IsNullOrEmpty(aluno?.ApplicationUserId))
                await _notificacaoService.CriarAsync(aluno.ApplicationUserId,
                    "Horas Validadas", $"O registo de horas do dia {registo.Data:dd/MM/yyyy} foi validado.");

            if (!string.IsNullOrEmpty(aluno?.Email))
                await _emailService.EnviarAsync(aluno.Email,
                    "SGEEP — Horas Validadas",
                    EmailTemplates.Envolver(
                        EmailTemplates.Saudacao(aluno.Nome) +
                        $"<p>O registo de horas do dia <strong>{registo.Data:dd/MM/yyyy}</strong> foi {EmailTemplates.BadgeEstado("validado", "sucesso")}.</p>" +
                        EmailTemplates.Assinatura()));

            TempData["Sucesso"] = $"Registo de {registo.Data:dd/MM/yyyy} validado!";
            return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
        }

        // POST: RegistoHoras/Rejeitar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Administrador,Professor")]
        public async Task<IActionResult> Rejeitar(int id)
        {
            var registo = await _context.RegistoHoras
                .Include(r => r.Estagio).ThenInclude(e => e.Aluno)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (registo == null) return NotFound();
            if (!await TemAcesso(registo.Estagio)) return Forbid();

            if (registo.Estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível rejeitar horas de estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
            }

            if (registo.Estado != EstadoHoras.Pendente)
            {
                TempData["Erro"] = "Este registo já foi processado.";
                return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
            }

            registo.Estado = EstadoHoras.Rejeitado;
            registo.DataValidacao = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Rejeitar", "RegistoHoras", registo.Id, $"Registo de horas de {registo.Data:dd/MM/yyyy} rejeitado (Estágio #{registo.EstagioId})");

            var aluno = registo.Estagio.Aluno;
            if (!string.IsNullOrEmpty(aluno?.ApplicationUserId))
                await _notificacaoService.CriarAsync(aluno.ApplicationUserId,
                    "Horas Rejeitadas", $"O registo de horas do dia {registo.Data:dd/MM/yyyy} foi rejeitado. Verifique e resubmeta.");

            if (!string.IsNullOrEmpty(aluno?.Email))
                await _emailService.EnviarAsync(aluno.Email,
                    "SGEEP — Horas Rejeitadas",
                    EmailTemplates.Envolver(
                        EmailTemplates.Saudacao(aluno.Nome) +
                        $"<p>O registo de horas do dia <strong>{registo.Data:dd/MM/yyyy}</strong> foi {EmailTemplates.BadgeEstado("rejeitado", "erro")}.</p>" +
                        EmailTemplates.CaixaAviso("Verifique e resubmeta o registo de horas.") +
                        EmailTemplates.Assinatura()));

            TempData["Erro"] = $"Registo de {registo.Data:dd/MM/yyyy} rejeitado.";
            return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
        }

        // POST: RegistoHoras/Apagar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Aluno")]
        public async Task<IActionResult> Apagar(int id)
        {
            var registo = await _context.RegistoHoras
                .Include(r => r.Estagio)
                .FirstOrDefaultAsync(r => r.Id == id);
            if (registo == null) return NotFound();

            if (!await TemAcesso(registo.Estagio)) return Forbid();

            if (registo.Estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível apagar registos de estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
            }

            if (registo.Estado != EstadoHoras.Pendente)
            {
                TempData["Erro"] = "Só é possível apagar registos pendentes.";
                return RedirectToAction(nameof(Index), new { estagioId = registo.EstagioId });
            }

            var dataRegisto = registo.Data;
            var estagioId = registo.EstagioId;
            _context.RegistoHoras.Remove(registo);
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Apagar", "RegistoHoras", id, $"Registo de horas de {dataRegisto:dd/MM/yyyy} apagado (Estágio #{estagioId})");

            TempData["Sucesso"] = "Registo apagado com sucesso!";
            return RedirectToAction(nameof(Index), new { estagioId });
        }

        private async Task<bool> TemAcesso(Estagio estagio)
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return false;

            if (User.IsInRole("Administrador")) return true;

            if (User.IsInRole("Professor"))
            {
                var professor = await _context.Professores
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.ApplicationUserId == userId && p.Ativo);
                if (professor == null) return false;
                if (professor.Id == estagio.ProfessorId) return true;
                if (professor.DiretorCurso)
                {
                    var cursoAluno = estagio.Aluno?.CursoId
                        ?? await _context.Alunos.Where(a => a.Id == estagio.AlunoId).Select(a => (int?)a.CursoId).FirstOrDefaultAsync();
                    return cursoAluno == professor.CursoId;
                }
                return false;
            }

            if (User.IsInRole("Aluno"))
            {
                var aluno = await _context.Alunos
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.ApplicationUserId == userId && a.Ativo);
                return aluno?.Id == estagio.AlunoId;
            }

            return false;
        }
    }
}