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
    public class RelatoriosController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly NotificacaoService _notificacaoService;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;
        private readonly IFicheiroStorageService _storage;
        private readonly ILogger<RelatoriosController> _logger;
        private readonly IWebHostEnvironment _env;

        public RelatoriosController(
            ApplicationDbContext context,
            UserManager<IdentityUser> userManager,
            NotificacaoService notificacaoService,
            AuditoriaService auditoria,
            IEmailService emailService,
            IFicheiroStorageService storage,
            ILogger<RelatoriosController> logger,
            IWebHostEnvironment env)
        {
            _context = context;
            _userManager = userManager;
            _notificacaoService = notificacaoService;
            _auditoria = auditoria;
            _emailService = emailService;
            _storage = storage;
            _logger = logger;
            _env = env;
        }

        // GET: Relatorios?estagioId=5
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

            var relatorios = await _context.Relatorios
                .AsNoTracking()
                .Where(r => r.EstagioId == estagioId)
                .OrderByDescending(r => r.DataSubmissao)
                .ToListAsync();

            ViewBag.Estagio = estagio;
            return View(relatorios);
        }

        // GET: Relatorios/Create?estagioId=5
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
                TempData["Erro"] = "Só é possível submeter relatórios em estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId });
            }

            return View(new RelatorioViewModel { EstagioId = estagioId });
        }

        // POST: Relatorios/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Aluno")]
        [RequestSizeLimit(11_534_336)] // 10 MB ficheiro + overhead multipart
        public async Task<IActionResult> Create(RelatorioViewModel vm)
        {
            if (!ModelState.IsValid) return View(vm);

            var estagio = await _context.Estagios.FindAsync(vm.EstagioId);
            if (estagio == null) return NotFound();
            if (!await TemAcesso(estagio)) return Forbid();

            if (estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível submeter relatórios em estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId = vm.EstagioId });
            }

            string? ficheiroPath = null;

            if (vm.Ficheiro != null)
            {
                if (vm.Ficheiro.Length == 0)
                {
                    ModelState.AddModelError("Ficheiro", "O ficheiro selecionado está vazio.");
                    return View(vm);
                }

                var extensoesPermitidas = new[] { ".pdf", ".docx", ".doc" };
                var extensao = Path.GetExtension(vm.Ficheiro.FileName).ToLowerInvariant();

                if (!extensoesPermitidas.Contains(extensao))
                {
                    ModelState.AddModelError("Ficheiro", "Apenas são permitidos ficheiros PDF, DOCX ou DOC.");
                    return View(vm);
                }

                if (vm.Ficheiro.Length > 10 * 1024 * 1024)
                {
                    ModelState.AddModelError("Ficheiro", "O ficheiro não pode exceder 10MB.");
                    return View(vm);
                }

                using (var checkStream = vm.Ficheiro.OpenReadStream())
                {
                    var headerBytes = await Helpers.ValidadorFicheiro.LerCabecalhoAsync(checkStream, 4);

                    if (!Helpers.ValidadorFicheiro.ValidarMagicBytes(headerBytes, extensao))
                    {
                        ModelState.AddModelError("Ficheiro", "O conteúdo do ficheiro não corresponde à extensão.");
                        return View(vm);
                    }
                }

                var nomeUnico = $"{Guid.NewGuid()}{extensao}";
                var contentType = ObterContentType(extensao);

                try
                {
                    using (var stream = vm.Ficheiro.OpenReadStream())
                        await _storage.EnviarAsync(stream, nomeUnico, contentType);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falha ao enviar ficheiro de relatório para storage (Estágio #{EstagioId})", vm.EstagioId);
                    var mensagem = _env.IsDevelopment()
                        ? $"Erro ao enviar o ficheiro: {ex.GetType().Name}: {ex.Message}"
                        : "Erro ao enviar o ficheiro. Tente novamente.";
                    ModelState.AddModelError("Ficheiro", mensagem);
                    return View(vm);
                }

                ficheiroPath = nomeUnico;
            }

            var relatorio = new Relatorio
            {
                EstagioId = vm.EstagioId,
                Titulo = vm.Titulo,
                Descricao = vm.Descricao,
                FicheiroPath = ficheiroPath,
                Estado = EstadoRelatorio.Submetido,
                DataSubmissao = DateTime.UtcNow
            };

            _context.Relatorios.Add(relatorio);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao guardar relatório (Estágio #{EstagioId})", vm.EstagioId);
                if (ficheiroPath != null)
                {
                    try { await _storage.ApagarAsync(ficheiroPath); }
                    catch (Exception cleanupEx)
                    {
                        _logger.LogWarning(cleanupEx, "Falha ao remover ficheiro órfão {Path}", ficheiroPath);
                    }
                }
                TempData["Erro"] = "Ocorreu um erro ao guardar o relatório. Tente novamente.";
                return View(vm);
            }

            await _auditoria.RegistarAsync("Criar", "Relatorio", relatorio.Id, $"Relatório '{relatorio.Titulo}' submetido (Estágio #{relatorio.EstagioId})");

            TempData["Sucesso"] = "Relatório submetido com sucesso!";
            return RedirectToAction(nameof(Index), new { estagioId = vm.EstagioId });
        }

        // GET: Relatorios/Avaliar/5
        [Authorize(Roles = "Administrador,Professor")]
        public async Task<IActionResult> Avaliar(int id)
        {
            var relatorio = await _context.Relatorios
                .AsNoTracking()
                .Include(r => r.Estagio).ThenInclude(e => e.Aluno)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (relatorio == null) return NotFound();
            if (!await TemAcesso(relatorio.Estagio)) return Forbid();

            if (relatorio.Estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível avaliar relatórios de estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId = relatorio.EstagioId });
            }

            if (relatorio.Estado != EstadoRelatorio.Submetido && relatorio.Estado != EstadoRelatorio.EmRevisao)
            {
                TempData["Erro"] = "Este relatório já foi avaliado.";
                return RedirectToAction(nameof(Index), new { estagioId = relatorio.EstagioId });
            }

            return View(new RelatorioViewModel
            {
                Id = relatorio.Id,
                EstagioId = relatorio.EstagioId,
                Titulo = relatorio.Titulo,
                Descricao = relatorio.Descricao,
                FicheiroPath = relatorio.FicheiroPath,
                ComentarioProfessor = relatorio.ComentarioProfessor,
                Estado = relatorio.Estado
            });
        }

        // POST: Relatorios/Avaliar
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Administrador,Professor")]
        public async Task<IActionResult> Avaliar(RelatorioViewModel vm, string? acao)
        {
            var relatorio = await _context.Relatorios
                .Include(r => r.Estagio).ThenInclude(e => e.Aluno)
                .FirstOrDefaultAsync(r => r.Id == vm.Id);
            if (relatorio == null) return NotFound();

            if (!await TemAcesso(relatorio.Estagio)) return Forbid();

            if (relatorio.Estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Só é possível avaliar relatórios de estágios ativos.";
                return RedirectToAction(nameof(Index), new { estagioId = relatorio.EstagioId });
            }

            if (relatorio.Estado != EstadoRelatorio.Submetido && relatorio.Estado != EstadoRelatorio.EmRevisao)
            {
                TempData["Erro"] = "Este relatório já foi avaliado.";
                return RedirectToAction(nameof(Index), new { estagioId = relatorio.EstagioId });
            }

            if (acao != "aprovar" && acao != "rejeitar")
                return BadRequest("Ação de avaliação inválida.");

            // O formulário de avaliação não submete Titulo/Descricao; validamos apenas ComentarioProfessor.
            ModelState.Remove(nameof(vm.Titulo));
            if (!ModelState.IsValid)
            {
                vm.EstagioId = relatorio.EstagioId;
                vm.Titulo = relatorio.Titulo;
                vm.Descricao = relatorio.Descricao;
                vm.FicheiroPath = relatorio.FicheiroPath;
                vm.Estado = relatorio.Estado;
                return View(vm);
            }

            var aprovado = acao == "aprovar";
            relatorio.ComentarioProfessor = vm.ComentarioProfessor;
            relatorio.DataAvaliacao = DateTime.UtcNow;
            relatorio.Estado = aprovado ? EstadoRelatorio.Aprovado : EstadoRelatorio.Rejeitado;

            await _context.SaveChangesAsync();

            var acaoAudit = aprovado ? "Aprovar" : "Rejeitar";
            var estadoTexto = aprovado ? "aprovado" : "rejeitado";
            await _auditoria.RegistarAsync(acaoAudit, "Relatorio", relatorio.Id,
                $"Relatório '{relatorio.Titulo}' {estadoTexto} (Estágio #{relatorio.EstagioId})");

            var aluno = relatorio.Estagio.Aluno;
            if (!string.IsNullOrEmpty(aluno?.ApplicationUserId))
                await _notificacaoService.CriarAsync(aluno.ApplicationUserId,
                    $"Relatório {(aprovado ? "Aprovado" : "Rejeitado")}",
                    $"O seu relatório '{relatorio.Titulo}' foi {estadoTexto}.");

            if (!string.IsNullOrEmpty(aluno?.Email))
            {
                var tipoEstado = aprovado ? "sucesso" : "erro";
                await _emailService.EnviarAsync(aluno.Email,
                    $"SGEEP — Relatório {(aprovado ? "Aprovado" : "Rejeitado")}",
                    EmailTemplates.Envolver(
                        EmailTemplates.Saudacao(aluno.Nome) +
                        $"<p>O seu relatório <strong>{EmailTemplates.Texto(relatorio.Titulo)}</strong> foi {EmailTemplates.BadgeEstado(estadoTexto, tipoEstado)}.</p>" +
                        (string.IsNullOrEmpty(vm.ComentarioProfessor) ? "" :
                            EmailTemplates.CaixaComentario("Comentário do Professor", vm.ComentarioProfessor)) +
                        EmailTemplates.Assinatura()));
            }

            TempData["Sucesso"] = aprovado
                ? "Relatório aprovado com sucesso!"
                : "Relatório rejeitado.";

            return RedirectToAction(nameof(Index), new { estagioId = relatorio.EstagioId });
        }

        // GET: Relatorios/Download/5
        public async Task<IActionResult> Download(int id, CancellationToken ct)
        {
            var relatorio = await _context.Relatorios
                .AsNoTracking()
                .Include(r => r.Estagio)
                .FirstOrDefaultAsync(r => r.Id == id, ct);

            if (relatorio == null || relatorio.FicheiroPath == null)
                return NotFound();

            if (!await TemAcesso(relatorio.Estagio)) return Forbid();

            var extensao = Path.GetExtension(relatorio.FicheiroPath).ToLowerInvariant();
            var nomeDownload = SanitizarNomeFicheiro(relatorio.Titulo, extensao);

            try
            {
                var urlAssinado = await _storage.GerarUrlDownloadAsync(
                    relatorio.FicheiroPath, nomeDownload, ct);
                return Redirect(urlAssinado);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao gerar link de download para relatório #{RelatorioId}", id);
                TempData["Erro"] = "Não foi possível gerar o link de download. Tente novamente.";
                return RedirectToAction(nameof(Index), new { estagioId = relatorio.EstagioId });
            }
        }

        internal static string ObterContentType(string extensao) => extensao.ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => "application/octet-stream"
        };

        private static string SanitizarNomeFicheiro(string titulo, string extensao)
        {
            var limpo = new string(titulo.Where(c =>
                char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.').ToArray()).Trim().Trim('.');
            if (string.IsNullOrEmpty(limpo)) limpo = "relatorio";
            if (limpo.Length > 80) limpo = limpo[..80];
            return limpo + extensao;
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