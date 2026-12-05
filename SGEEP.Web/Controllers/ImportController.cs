using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using SGEEP.Core.Entities;
using SGEEP.Infrastructure.Data;
using SGEEP.Web.Helpers;
using SGEEP.Web.Models.ViewModels;
using SGEEP.Web.Services;
using SGEEP.Web.Validation;

namespace SGEEP.Web.Controllers
{
    [Authorize(Roles = "Administrador")]
    public class ImportController : Controller
    {
        private const long MaxTamanhoFicheiroBytes = 10 * 1024 * 1024; // 10 MB
        private const int MaxLinhasImportacao = 1000;
        private static readonly EmailAddressAttribute EmailValidator = new();

        private static readonly XLColor ExcelHeaderBg = XLColor.FromHtml("#F5F5F5");
        private static readonly XLColor ExcelHeaderText = XLColor.FromHtml("#111111");
        private static readonly XLColor ExcelBorder = XLColor.FromHtml("#E5E7EB");

        private readonly ApplicationDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;
        private readonly ContaIdentityService _contaIdentity;
        private readonly ILogger<ImportController> _logger;
        private readonly IWebHostEnvironment _env;

        public ImportController(
            ApplicationDbContext context,
            UserManager<IdentityUser> userManager,
            AuditoriaService auditoria,
            IEmailService emailService,
            ContaIdentityService contaIdentity,
            ILogger<ImportController> logger,
            IWebHostEnvironment env)
        {
            _context = context;
            _userManager = userManager;
            _auditoria = auditoria;
            _emailService = emailService;
            _contaIdentity = contaIdentity;
            _logger = logger;
            _env = env;
        }

        // GET: Import
        public IActionResult Index()
        {
            return View();
        }

        // POST: Import/Importar
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(11_534_336)] // 10 MB ficheiro + overhead multipart
        public async Task<IActionResult> Importar(ImportViewModel vm)
        {
            if (vm.TipoImportacao != "Professores" && vm.TipoImportacao != "Alunos")
            {
                TempData["Erro"] = "Tipo de importação inválido. Selecione Professores ou Alunos.";
                return RedirectToAction(nameof(Index));
            }

            if (vm.Ficheiro == null || vm.Ficheiro.Length == 0)
            {
                TempData["Erro"] = "Por favor selecione um ficheiro não vazio.";
                return RedirectToAction(nameof(Index));
            }

            if (vm.Ficheiro.Length > MaxTamanhoFicheiroBytes)
            {
                TempData["Erro"] = "O ficheiro não pode exceder 10MB.";
                return RedirectToAction(nameof(Index));
            }

            var extensao = Path.GetExtension(vm.Ficheiro.FileName).ToLowerInvariant();
            if (extensao != ".xlsx" && extensao != ".csv")
            {
                TempData["Erro"] = "Formato de ficheiro não suportado. Use XLSX ou CSV.";
                return RedirectToAction(nameof(Index));
            }

            List<string[]> linhas;
            try
            {
                linhas = extensao == ".xlsx"
                    ? LerXlsx(vm.Ficheiro)
                    : LerCsv(vm.Ficheiro);
            }
            catch (InvalidOperationException ex)
            {
                TempData["Erro"] = ex.Message;
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro ao ler ficheiro de importação ({Extensao})", extensao);
                TempData["Erro"] = _env.IsDevelopment()
                    ? $"Erro ao ler o ficheiro: {ex.Message}"
                    : "Não foi possível ler o ficheiro. Verifique se o formato é válido.";
                return RedirectToAction(nameof(Index));
            }

            if (linhas.Count == 0)
            {
                TempData["Erro"] = "O ficheiro está vazio.";
                return RedirectToAction(nameof(Index));
            }

            var resultado = vm.TipoImportacao == "Professores"
                ? await ImportarProfessores(linhas)
                : await ImportarAlunos(linhas);

            return View("Resultado", resultado);
        }

        // GET: Import/DescarregarTemplate?tipo=Professores
        public IActionResult DescarregarTemplate(string? tipo)
        {
            var ehProfessores = string.Equals(tipo, "Professores", StringComparison.OrdinalIgnoreCase);
            var nomeNormalizado = ehProfessores ? "professores" : "alunos";

            using var workbook = new XLWorkbook();

            if (ehProfessores)
            {
                var ws = workbook.Worksheets.Add("Professores");
                var headers = new[] { "Nome", "Email", "Telefone", "NIF", "CodigoCurso" };
                EstilizarCabecalho(ws, headers);
                ws.Cell(2, 1).Value = "João Silva";
                ws.Cell(2, 2).Value = "joao.silva@escola.pt";
                ws.Cell(2, 3).Value = "912345678";
                ws.Cell(2, 4).Value = "123456789"; // NIF válido (dígito de controlo 9)
                ws.Cell(2, 5).Value = "PRG";
                ws.Columns().AdjustToContents();
            }
            else
            {
                var ws = workbook.Worksheets.Add("Alunos");
                var headers = new[] { "Nome", "Email", "Telefone", "NIF", "NumeroAluno", "Turma", "CodigoCurso" };
                EstilizarCabecalho(ws, headers);
                ws.Cell(2, 1).Value = "Maria Santos";
                ws.Cell(2, 2).Value = "maria.santos@escola.pt";
                ws.Cell(2, 3).Value = "913456789";
                ws.Cell(2, 4).Value = "987654322"; // NIF válido (dígito de controlo 2)
                ws.Cell(2, 5).Value = "2024001";
                ws.Cell(2, 6).Value = "12ºA";
                ws.Cell(2, 7).Value = "PRG";
                ws.Columns().AdjustToContents();
            }

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return File(stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"template_{nomeNormalizado}.xlsx");
        }

        private static void EstilizarCabecalho(IXLWorksheet ws, string[] headers)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(1, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = ExcelHeaderText;
                cell.Style.Fill.BackgroundColor = ExcelHeaderBg;
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = ExcelBorder;
            }
        }

        private static bool EmailValido(string email) =>
            email.Length <= 100 &&
            EmailValidator.IsValid(email) &&
            MailboxAddress.TryParse(email, out _);

        private async Task<ImportResultadoViewModel> ImportarProfessores(List<string[]> linhas)
        {
            var emailConfigurado = _emailService.EstaConfigurado;
            var resultado = new ImportResultadoViewModel
            {
                TipoImportacao = "Professores",
                TotalLinhas = linhas.Count,
                EmailConfigurado = emailConfigurado
            };

            var cursos = await _context.Cursos.AsNoTracking().Where(c => c.Ativo).ToListAsync();
            var nifsExistentes = new HashSet<string>(
                await _context.Professores.AsNoTracking().Select(p => p.NIF).ToListAsync(),
                StringComparer.Ordinal);
            var emailsExistentes = new HashSet<string>(
                await _context.Professores.AsNoTracking().Select(p => p.Email).ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < linhas.Count; i++)
            {
                var campos = linhas[i];
                var linhaNum = i + 2;

                if (campos.Length < 5)
                {
                    AdicionarErro(resultado, linhaNum, campos.Length > 0 ? campos[0] : "—",
                        "Número insuficiente de colunas. Esperado: Nome, Email, Telefone, NIF, CodigoCurso");
                    continue;
                }

                var nome = campos[0].Trim();
                var email = campos[1].Trim();
                var telefone = campos[2].Trim();
                var nif = campos[3].Trim();
                var codigoCurso = campos[4].Trim();

                if (string.IsNullOrEmpty(nome) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(nif))
                {
                    AdicionarErro(resultado, linhaNum, nome, "Nome, Email e NIF são obrigatórios.");
                    continue;
                }

                if (nome.Length > 100)
                {
                    AdicionarErro(resultado, linhaNum, nome[..100], "O nome excede o limite de 100 caracteres.");
                    continue;
                }

                if (telefone.Length > 20)
                {
                    AdicionarErro(resultado, linhaNum, nome, "O telefone excede o limite de 20 caracteres.");
                    continue;
                }

                if (!EmailValido(email))
                {
                    AdicionarErro(resultado, linhaNum, nome, $"Email '{email}' inválido ou demasiado longo (máx. 100).");
                    continue;
                }

                var erroNif = NifValidationAttribute.ValidarMensagem(nif);
                if (erroNif != null)
                {
                    AdicionarErro(resultado, linhaNum, nome, $"NIF '{nif}' inválido: {erroNif}.");
                    continue;
                }

                var curso = cursos.FirstOrDefault(c => c.Codigo.Equals(codigoCurso, StringComparison.OrdinalIgnoreCase));
                if (curso == null)
                {
                    AdicionarErro(resultado, linhaNum, nome, $"Código de curso '{codigoCurso}' não encontrado.");
                    continue;
                }

                if (nifsExistentes.Contains(nif))
                {
                    AdicionarErro(resultado, linhaNum, nome, "Já existe um professor com este NIF.");
                    continue;
                }

                if (emailsExistentes.Contains(email) || await _userManager.FindByEmailAsync(email) != null)
                {
                    AdicionarErro(resultado, linhaNum, nome, "Já existe uma conta com este email.");
                    continue;
                }

                var user = new IdentityUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true
                };

                var passwordTemporaria = PasswordGenerator.GerarTemporaria();
                var identityResult = await _userManager.CreateAsync(user, passwordTemporaria);
                if (!identityResult.Succeeded)
                {
                    AdicionarErro(resultado, linhaNum, nome,
                        string.Join("; ", identityResult.Errors.Select(e => e.Description)));
                    continue;
                }

                await _userManager.AddToRoleAsync(user, "Professor");
                await _userManager.AddClaimAsync(user, new Claim("MustChangePassword", "true"));

                var professor = new Professor
                {
                    Nome = nome,
                    Email = email,
                    Telefone = string.IsNullOrEmpty(telefone) ? null : telefone,
                    NIF = nif,
                    CursoId = curso.Id,
                    ApplicationUserId = user.Id,
                    Ativo = true
                };

                _context.Professores.Add(professor);
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException ex)
                {
                    _context.Entry(professor).State = EntityState.Detached;
                    await _contaIdentity.ApagarSeguroAsync(user);
                    _logger.LogWarning(ex, "Erro ao guardar professor importado na linha {Linha}", linhaNum);
                    AdicionarErro(resultado, linhaNum, nome, "Erro ao gravar na base de dados (possível duplicado concorrente).");
                    continue;
                }

                nifsExistentes.Add(nif);
                emailsExistentes.Add(email);

                await _auditoria.RegistarAsync("Importar", "Professor", professor.Id,
                    $"Professor '{professor.Nome}' importado via ficheiro");

                if (emailConfigurado)
                {
                    await _emailService.EnviarAsync(email,
                        "SGEEP — Conta Criada",
                        EmailTemplates.Envolver(
                            EmailTemplates.Saudacao(nome) +
                            "<p>Foi criada uma conta no SGEEP para si.</p>" +
                            EmailTemplates.TabelaCredenciais(email, passwordTemporaria) +
                            EmailTemplates.CaixaAviso("Deverá alterar a password no primeiro acesso.") +
                            EmailTemplates.Assinatura()));
                }

                resultado.Resultados.Add(new ImportLinhaResultado
                {
                    Linha = linhaNum,
                    Nome = nome,
                    Email = email,
                    Importado = true,
                    Mensagem = $"Professor importado com sucesso. Curso: {curso.Nome}",
                    PasswordTemporaria = emailConfigurado ? null : passwordTemporaria
                });
                resultado.Sucesso++;
            }

            return resultado;
        }

        private async Task<ImportResultadoViewModel> ImportarAlunos(List<string[]> linhas)
        {
            var emailConfigurado = _emailService.EstaConfigurado;
            var resultado = new ImportResultadoViewModel
            {
                TipoImportacao = "Alunos",
                TotalLinhas = linhas.Count,
                EmailConfigurado = emailConfigurado
            };

            var cursos = await _context.Cursos.AsNoTracking().Where(c => c.Ativo).ToListAsync();
            var nifsExistentes = new HashSet<string>(
                await _context.Alunos.AsNoTracking().Select(a => a.NIF).ToListAsync(),
                StringComparer.Ordinal);
            var numerosExistentes = new HashSet<string>(
                await _context.Alunos.AsNoTracking().Select(a => a.NumeroAluno).ToListAsync(),
                StringComparer.Ordinal);
            var emailsExistentes = new HashSet<string>(
                await _context.Alunos.AsNoTracking().Select(a => a.Email).ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < linhas.Count; i++)
            {
                var campos = linhas[i];
                var linhaNum = i + 2;

                if (campos.Length < 7)
                {
                    AdicionarErro(resultado, linhaNum, campos.Length > 0 ? campos[0] : "—",
                        "Número insuficiente de colunas. Esperado: Nome, Email, Telefone, NIF, NumeroAluno, Turma, CodigoCurso");
                    continue;
                }

                var nome = campos[0].Trim();
                var email = campos[1].Trim();
                var telefone = campos[2].Trim();
                var nif = campos[3].Trim();
                var numeroAluno = campos[4].Trim();
                var turma = campos[5].Trim();
                var codigoCurso = campos[6].Trim();

                if (string.IsNullOrEmpty(nome) || string.IsNullOrEmpty(email) ||
                    string.IsNullOrEmpty(nif) || string.IsNullOrEmpty(numeroAluno) ||
                    string.IsNullOrEmpty(turma))
                {
                    AdicionarErro(resultado, linhaNum, nome, "Nome, Email, NIF, NumeroAluno e Turma são obrigatórios.");
                    continue;
                }

                if (nome.Length > 100 || telefone.Length > 20 || numeroAluno.Length > 20 || turma.Length > 10)
                {
                    AdicionarErro(resultado, linhaNum, nome.Length > 100 ? nome[..100] : nome,
                        "Um ou mais campos excedem o tamanho máximo (Nome: 100, Telefone: 20, Nº Aluno: 20, Turma: 10).");
                    continue;
                }

                if (!EmailValido(email))
                {
                    AdicionarErro(resultado, linhaNum, nome, $"Email '{email}' inválido ou demasiado longo (máx. 100).");
                    continue;
                }

                var erroNif = NifValidationAttribute.ValidarMensagem(nif);
                if (erroNif != null)
                {
                    AdicionarErro(resultado, linhaNum, nome, $"NIF '{nif}' inválido: {erroNif}.");
                    continue;
                }

                var curso = cursos.FirstOrDefault(c => c.Codigo.Equals(codigoCurso, StringComparison.OrdinalIgnoreCase));
                if (curso == null)
                {
                    AdicionarErro(resultado, linhaNum, nome, $"Código de curso '{codigoCurso}' não encontrado.");
                    continue;
                }

                if (nifsExistentes.Contains(nif))
                {
                    AdicionarErro(resultado, linhaNum, nome, "Já existe um aluno com este NIF.");
                    continue;
                }

                if (numerosExistentes.Contains(numeroAluno))
                {
                    AdicionarErro(resultado, linhaNum, nome, "Já existe um aluno com este número.");
                    continue;
                }

                if (emailsExistentes.Contains(email) || await _userManager.FindByEmailAsync(email) != null)
                {
                    AdicionarErro(resultado, linhaNum, nome, "Já existe uma conta com este email.");
                    continue;
                }

                var user = new IdentityUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true
                };

                var passwordTemporaria = PasswordGenerator.GerarTemporaria();
                var identityResult = await _userManager.CreateAsync(user, passwordTemporaria);
                if (!identityResult.Succeeded)
                {
                    AdicionarErro(resultado, linhaNum, nome,
                        string.Join("; ", identityResult.Errors.Select(e => e.Description)));
                    continue;
                }

                await _userManager.AddToRoleAsync(user, "Aluno");
                await _userManager.AddClaimAsync(user, new Claim("MustChangePassword", "true"));

                var aluno = new Aluno
                {
                    Nome = nome,
                    Email = email,
                    Telefone = string.IsNullOrEmpty(telefone) ? null : telefone,
                    NIF = nif,
                    NumeroAluno = numeroAluno,
                    Turma = turma,
                    CursoId = curso.Id,
                    ApplicationUserId = user.Id,
                    Ativo = true
                };

                _context.Alunos.Add(aluno);
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException ex)
                {
                    _context.Entry(aluno).State = EntityState.Detached;
                    await _contaIdentity.ApagarSeguroAsync(user);
                    _logger.LogWarning(ex, "Erro ao guardar aluno importado na linha {Linha}", linhaNum);
                    AdicionarErro(resultado, linhaNum, nome, "Erro ao gravar na base de dados (possível duplicado concorrente).");
                    continue;
                }

                nifsExistentes.Add(nif);
                numerosExistentes.Add(numeroAluno);
                emailsExistentes.Add(email);

                await _auditoria.RegistarAsync("Importar", "Aluno", aluno.Id,
                    $"Aluno '{aluno.Nome}' importado via ficheiro");

                if (emailConfigurado)
                {
                    await _emailService.EnviarAsync(email,
                        "SGEEP — Conta Criada",
                        EmailTemplates.Envolver(
                            EmailTemplates.Saudacao(nome) +
                            "<p>Foi criada uma conta no SGEEP para si.</p>" +
                            EmailTemplates.TabelaCredenciais(email, passwordTemporaria) +
                            EmailTemplates.CaixaAviso("Deverá alterar a password no primeiro acesso.") +
                            EmailTemplates.Assinatura()));
                }

                resultado.Resultados.Add(new ImportLinhaResultado
                {
                    Linha = linhaNum,
                    Nome = nome,
                    Email = email,
                    Importado = true,
                    Mensagem = $"Aluno importado com sucesso. Curso: {curso.Nome}, Turma: {turma}",
                    PasswordTemporaria = emailConfigurado ? null : passwordTemporaria
                });
                resultado.Sucesso++;
            }

            return resultado;
        }

        private static void AdicionarErro(ImportResultadoViewModel resultado, int linha, string nome, string mensagem)
        {
            resultado.Resultados.Add(new ImportLinhaResultado
            {
                Linha = linha,
                Nome = string.IsNullOrWhiteSpace(nome) ? "—" : nome,
                Importado = false,
                Mensagem = mensagem
            });
            resultado.Erros++;
        }

        private static List<string[]> LerXlsx(IFormFile ficheiro)
        {
            var linhas = new List<string[]>();
            using var stream = ficheiro.OpenReadStream();
            using var workbook = new XLWorkbook(stream);
            var ws = workbook.Worksheets.First();

            var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
            var lastCol = Math.Min(ws.LastColumnUsed()?.ColumnNumber() ?? 0, 20);

            if (lastRow - 1 > MaxLinhasImportacao)
                throw new InvalidOperationException($"O ficheiro excede o limite máximo de {MaxLinhasImportacao} linhas por importação.");

            for (int row = 2; row <= lastRow; row++)
            {
                var campos = new string[lastCol];
                bool linhaVazia = true;
                for (int col = 1; col <= lastCol; col++)
                {
                    campos[col - 1] = ws.Cell(row, col).GetString().Trim();
                    if (!string.IsNullOrEmpty(campos[col - 1]))
                        linhaVazia = false;
                }
                if (!linhaVazia)
                    linhas.Add(campos);
            }

            return linhas;
        }

        private static List<string[]> LerCsv(IFormFile ficheiro)
        {
            var linhas = new List<string[]>();
            using var reader = new StreamReader(ficheiro.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            // Detetar separador uma única vez a partir do cabeçalho
            var cabecalho = reader.ReadLine();
            if (cabecalho == null) return linhas;

            var separador = cabecalho.Count(c => c == ';') >= cabecalho.Count(c => c == ',') ? ';' : ',';

            string? linha;
            while ((linha = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(linha)) continue;

                if (linhas.Count >= MaxLinhasImportacao)
                    throw new InvalidOperationException($"O ficheiro excede o limite máximo de {MaxLinhasImportacao} linhas por importação.");

                linhas.Add(AnalisarLinhaCsv(linha, separador));
            }

            return linhas;
        }

        /// <summary>
        /// Parser CSV RFC-4180 simples com suporte a campos entre aspas e aspas escapadas (<c>""</c>).
        /// </summary>
        internal static string[] AnalisarLinhaCsv(string linha, char separador)
        {
            var campos = new List<string>();
            var atual = new StringBuilder();
            bool entreAspas = false;

            for (int i = 0; i < linha.Length; i++)
            {
                var c = linha[i];
                if (entreAspas)
                {
                    if (c == '"')
                    {
                        if (i + 1 < linha.Length && linha[i + 1] == '"')
                        {
                            atual.Append('"');
                            i++;
                        }
                        else
                        {
                            entreAspas = false;
                        }
                    }
                    else
                    {
                        atual.Append(c);
                    }
                }
                else if (c == '"')
                {
                    entreAspas = true;
                }
                else if (c == separador)
                {
                    campos.Add(atual.ToString().Trim());
                    atual.Clear();
                }
                else
                {
                    atual.Append(c);
                }
            }

            campos.Add(atual.ToString().Trim());
            return campos.ToArray();
        }
    }
}
