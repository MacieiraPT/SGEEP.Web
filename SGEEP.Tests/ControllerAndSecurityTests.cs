using System.Reflection;
using System.Security.Claims;
using System.Text;
using ClosedXML.Excel;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using SGEEP.Core.Entities;
using SGEEP.Core.Enums;
using SGEEP.Infrastructure.Data;
using SGEEP.Web.Areas.Identity.Pages.Account.Manage;
using SGEEP.Web.Controllers;
using SGEEP.Web.Helpers;
using SGEEP.Web.Middleware;
using SGEEP.Web.Models;
using SGEEP.Web.Models.ViewModels;
using SGEEP.Web.Services;
using SGEEP.Web.Validation;

namespace SGEEP.Tests
{
    public class ControllerAndSecurityTests
    {
        private static ClaimsPrincipal CriarPrincipal(string userId, string email, params string[] roles)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, userId),
                new(ClaimTypes.Name, email),
                new(ClaimTypes.Email, email)
            };
            foreach (var role in roles)
                claims.Add(new Claim(ClaimTypes.Role, role));

            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        private static void ConfigurarController(Controller controller, ClaimsPrincipal user)
        {
            var httpContext = new DefaultHttpContext { User = user };
            controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
            controller.TempData = new TempDataDictionary(httpContext, Mock.Of<ITempDataProvider>());
        }

        private static Mock<UserManager<IdentityUser>> CriarMockUserManager()
        {
            var store = new Mock<IUserStore<IdentityUser>>();
            return new Mock<UserManager<IdentityUser>>(
                store.Object, null!, null!, null!, null!, null!, null!, null!, null!);
        }

        private static AuditoriaService CriarAuditoria(ApplicationDbContext db, ClaimsPrincipal? user = null)
        {
            var accessor = new Mock<IHttpContextAccessor>();
            var ctx = new DefaultHttpContext();
            if (user != null) ctx.User = user;
            accessor.Setup(a => a.HttpContext).Returns(ctx);
            return new AuditoriaService(db, accessor.Object);
        }

        private static async Task<(Curso Curso1, Curso Curso2, Professor Prof1, Aluno Aluno1, Aluno Aluno2, Empresa Emp, Estagio Estagio1)>
            SemearCenarioBaseAsync(ApplicationDbContext db)
        {
            var c1 = new Curso { Id = 1, Nome = "Programação", Codigo = "PRG", Ativo = true };
            var c2 = new Curso { Id = 2, Nome = "Turismo", Codigo = "TUR", Ativo = true };
            db.Cursos.AddRange(c1, c2);

            var p1 = new Professor
            {
                Id = 1, Nome = "Prof Ana", Email = "ana@escola.pt", NIF = "123456789",
                CursoId = 1, ApplicationUserId = "prof-1", Ativo = true, DiretorCurso = false
            };
            db.Professores.Add(p1);

            var a1 = new Aluno
            {
                Id = 1, Nome = "Aluno Um", Email = "a1@escola.pt", NIF = "111111118",
                NumeroAluno = "2024001", Turma = "12A", CursoId = 1, ApplicationUserId = "aluno-1", Ativo = true
            };
            var a2 = new Aluno
            {
                Id = 2, Nome = "Aluno Dois", Email = "a2@escola.pt", NIF = "222222226",
                NumeroAluno = "2024002", Turma = "12B", CursoId = 2, ApplicationUserId = "aluno-2", Ativo = true
            };
            db.Alunos.AddRange(a1, a2);

            var emp = new Empresa
            {
                Id = 1, Nome = "Empresa Alfa", NIF = "500000008", Morada = "Rua A",
                Cidade = "Porto", NomeTutor = "Tutor", EmailTutor = "tutor@alfa.pt",
                ApplicationUserId = "emp-1", Ativa = true
            };
            db.Empresas.Add(emp);

            var e1 = new Estagio
            {
                Id = 1, AlunoId = 1, EmpresaId = 1, ProfessorId = 1,
                DataInicio = DateTime.Today.AddDays(-10), DataFim = DateTime.Today.AddDays(30),
                TotalHorasPrevistas = 210, Estado = EstadoEstagio.Ativo
            };
            db.Estagios.Add(e1);
            await db.SaveChangesAsync();

            return (c1, c2, p1, a1, a2, emp, e1);
        }

        [Fact]
        public async Task ExportController_ProfessorSemPerfilAtivo_DevolveForbidEmTodosOsExports()
        {
            using var db = TestDbHelper.CreateContext(nameof(ExportController_ProfessorSemPerfilAtivo_DevolveForbidEmTodosOsExports));
            await SemearCenarioBaseAsync(db);

            var controller = new ExportController(db);
            // Utilizador com role Professor cujo ApplicationUserId não existe (ou foi desativado)
            ConfigurarController(controller, CriarPrincipal("prof-desconhecido", "ghost@escola.pt", "Professor"));

            Assert.IsType<ForbidResult>(await controller.EstagiosExcel());
            Assert.IsType<ForbidResult>(await controller.EstagiosPdf());
            Assert.IsType<ForbidResult>(await controller.AlunosExcel());
            Assert.IsType<ForbidResult>(await controller.EmpresasExcel());
        }

        [Fact]
        public async Task ExportController_AlunosExcel_ProfessorSoExportaProprioCurso()
        {
            using var db = TestDbHelper.CreateContext(nameof(ExportController_AlunosExcel_ProfessorSoExportaProprioCurso));
            await SemearCenarioBaseAsync(db);

            var controller = new ExportController(db);
            ConfigurarController(controller, CriarPrincipal("prof-1", "outro-email-apos-edicao@escola.pt", "Professor"));

            var result = Assert.IsType<FileContentResult>(await controller.AlunosExcel());
            using var ms = new MemoryStream(result.FileContents);
            using var wb = new XLWorkbook(ms);
            var ws = wb.Worksheet("Alunos");

            // Linha 1 header + linha 2 Aluno Um (Aluno Dois pertence ao curso 2)
            Assert.Equal(2, ws.LastRowUsed()!.RowNumber());
            Assert.Equal("Aluno Um", ws.Cell(2, 2).GetString());
        }

        [Fact]
        public async Task EmpresasController_Create_EscapaHtmlDoNomeNoEmail()
        {
            using var db = TestDbHelper.CreateContext(nameof(EmpresasController_Create_EscapaHtmlDoNomeNoEmail));
            var um = CriarMockUserManager();
            um.Setup(x => x.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((IdentityUser?)null);
            um.Setup(x => x.CreateAsync(It.IsAny<IdentityUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
            um.Setup(x => x.AddToRoleAsync(It.IsAny<IdentityUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
            um.Setup(x => x.AddClaimAsync(It.IsAny<IdentityUser>(), It.IsAny<Claim>())).ReturnsAsync(IdentityResult.Success);

            string? corpoEnviado = null;
            var emailMock = new Mock<IEmailService>();
            emailMock.Setup(x => x.EnviarAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<string, string, string>((_, _, corpo) => corpoEnviado = corpo)
                .Returns(Task.CompletedTask);

            var admin = CriarPrincipal("admin-1", "admin@sgeep.pt", "Administrador");
            var conta = new ContaIdentityService(um.Object, Mock.Of<ILogger<ContaIdentityService>>());
            var controller = new EmpresasController(db, um.Object, CriarAuditoria(db, admin), emailMock.Object, conta);
            ConfigurarController(controller, admin);

            var vm = new EmpresaViewModel
            {
                Nome = "Acme <script>alert(1)</script> & Co",
                NIF = "123456789",
                Morada = "Rua X",
                Cidade = "Lisboa",
                NomeTutor = "Carlos",
                EmailTutor = "carlos@acme.pt",
                Ativa = true
            };

            var res = await controller.Create(vm);
            Assert.IsType<RedirectToActionResult>(res);
            Assert.NotNull(corpoEnviado);
            Assert.DoesNotContain("<script>", corpoEnviado);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", corpoEnviado);
        }

        [Fact]
        public async Task RegistoHorasController_PermiteRessubmeterDiaRejeitadoEBloqueiaPendente()
        {
            using var db = TestDbHelper.CreateContext(nameof(RegistoHorasController_PermiteRessubmeterDiaRejeitadoEBloqueiaPendente));
            await SemearCenarioBaseAsync(db);
            var dia = DateOnly.FromDateTime(DateTime.Today.AddDays(-2));

            db.RegistoHoras.Add(new RegistoHoras
            {
                EstagioId = 1, Data = dia,
                HoraEntrada = new TimeOnly(9, 0), HoraSaida = new TimeOnly(17, 0),
                Estado = EstadoHoras.Rejeitado
            });
            await db.SaveChangesAsync();

            var um = CriarMockUserManager();
            um.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns("aluno-1");
            var alunoUser = CriarPrincipal("aluno-1", "a1@escola.pt", "Aluno");

            var controller = new RegistoHorasController(
                db, um.Object, new NotificacaoService(db), CriarAuditoria(db, alunoUser), Mock.Of<IEmailService>());
            ConfigurarController(controller, alunoUser);

            var vm = new RegistoHorasViewModel
            {
                EstagioId = 1, Data = dia,
                HoraEntrada = new TimeOnly(9, 0), HoraSaida = new TimeOnly(17, 0),
                HoraPausa = new TimeOnly(1, 0)
            };

            // 1ª ressubmissão após rejeição deve ser aceite
            var res1 = await controller.Create(vm);
            Assert.IsType<RedirectToActionResult>(res1);
            Assert.Equal(2, await db.RegistoHoras.CountAsync(r => r.EstagioId == 1 && r.Data == dia));

            // 2ª submissão com um registo já Pendente deve ser bloqueada
            var res2 = await controller.Create(vm);
            Assert.IsType<ViewResult>(res2);
            Assert.False(controller.ModelState.IsValid);
        }

        [Fact]
        public async Task RegistoHorasController_Rejeitar_PreencheDataValidacaoECriaNotificacao()
        {
            using var db = TestDbHelper.CreateContext(nameof(RegistoHorasController_Rejeitar_PreencheDataValidacaoECriaNotificacao));
            await SemearCenarioBaseAsync(db);
            var registo = new RegistoHoras
            {
                EstagioId = 1, Data = DateOnly.FromDateTime(DateTime.Today.AddDays(-1)),
                HoraEntrada = new TimeOnly(9, 0), HoraSaida = new TimeOnly(17, 0),
                Estado = EstadoHoras.Pendente
            };
            db.RegistoHoras.Add(registo);
            await db.SaveChangesAsync();

            var um = CriarMockUserManager();
            um.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns("prof-1");
            var profUser = CriarPrincipal("prof-1", "ana@escola.pt", "Professor");

            var controller = new RegistoHorasController(
                db, um.Object, new NotificacaoService(db), CriarAuditoria(db, profUser), Mock.Of<IEmailService>());
            ConfigurarController(controller, profUser);

            var res = await controller.Rejeitar(registo.Id);
            Assert.IsType<RedirectToActionResult>(res);

            var atualizado = await db.RegistoHoras.FindAsync(registo.Id);
            Assert.Equal(EstadoHoras.Rejeitado, atualizado!.Estado);
            Assert.NotNull(atualizado.DataValidacao);
            Assert.Equal(1, await db.Notificacoes.CountAsync(n => n.ApplicationUserId == "aluno-1"));
        }

        [Fact]
        public async Task RelatoriosController_Avaliar_ValidaAcaoEstadoETipoDeAuditoria()
        {
            using var db = TestDbHelper.CreateContext(nameof(RelatoriosController_Avaliar_ValidaAcaoEstadoETipoDeAuditoria));
            await SemearCenarioBaseAsync(db);
            var rel = new Relatorio
            {
                EstagioId = 1, Titulo = "Relatório Intermédio", Estado = EstadoRelatorio.Submetido
            };
            db.Relatorios.Add(rel);
            await db.SaveChangesAsync();

            var um = CriarMockUserManager();
            um.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns("prof-1");
            var profUser = CriarPrincipal("prof-1", "ana@escola.pt", "Professor");

            var controller = new RelatoriosController(
                db, um.Object, new NotificacaoService(db), CriarAuditoria(db, profUser),
                Mock.Of<IEmailService>(), Mock.Of<IFicheiroStorageService>(),
                Mock.Of<ILogger<RelatoriosController>>(), Mock.Of<IWebHostEnvironment>());
            ConfigurarController(controller, profUser);

            // Ação inválida deve devolver 400 BadRequest
            var bad = await controller.Avaliar(new RelatorioViewModel { Id = rel.Id }, "invalida");
            Assert.IsType<BadRequestObjectResult>(bad);

            // Aprovação válida cria notificação e auditoria sem gralha ("aprovado", não "aprovardo")
            var ok = await controller.Avaliar(new RelatorioViewModel { Id = rel.Id, ComentarioProfessor = "Bom trabalho" }, "aprovar");
            Assert.IsType<RedirectToActionResult>(ok);
            var audit = await db.RegistosAuditoria.SingleAsync();
            Assert.Contains("aprovado", audit.Detalhes);
            Assert.DoesNotContain("aprovardo", audit.Detalhes);
            Assert.Equal(1, await db.Notificacoes.CountAsync(n => n.ApplicationUserId == "aluno-1"));

            // Tentar reavaliar relatório já aprovado é bloqueado
            var dup = await controller.Avaliar(new RelatorioViewModel { Id = rel.Id }, "rejeitar");
            Assert.IsType<RedirectToActionResult>(dup);
            Assert.Equal(EstadoRelatorio.Aprovado, (await db.Relatorios.FindAsync(rel.Id))!.Estado);
        }

        [Fact]
        public void RelatoriosController_ObterContentType_MapeiaDocCorretamente()
        {
            Assert.Equal("application/pdf", RelatoriosController.ObterContentType(".pdf"));
            Assert.Equal("application/msword", RelatoriosController.ObterContentType(".doc"));
            Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                RelatoriosController.ObterContentType(".docx"));
        }

        [Fact]
        public async Task AccountController_ResetPassword_NaoDesbloqueiaContaDesativada()
        {
            using var db = TestDbHelper.CreateContext(nameof(AccountController_ResetPassword_NaoDesbloqueiaContaDesativada));
            var um = CriarMockUserManager();
            var desativado = new IdentityUser
            {
                Id = "user-off",
                Email = "off@escola.pt",
                LockoutEnabled = true,
                LockoutEnd = DateTimeOffset.MaxValue
            };
            um.Setup(x => x.FindByIdAsync("user-off")).ReturnsAsync(desativado);

            var admin = CriarPrincipal("admin-1", "admin@sgeep.pt", "Administrador");
            var controller = new AccountController(um.Object, null!, db, CriarAuditoria(db, admin), Mock.Of<IEmailService>());
            ConfigurarController(controller, admin);

            var res = await controller.ResetPasswordConfirmed("user-off");
            Assert.IsType<RedirectToActionResult>(res);
            Assert.NotNull(controller.TempData["Erro"]);
            um.Verify(x => x.ResetPasswordAsync(It.IsAny<IdentityUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            um.Verify(x => x.SetLockoutEndDateAsync(It.IsAny<IdentityUser>(), null), Times.Never);
        }

        [Fact]
        public async Task DashboardController_PerfilInexistenteOuInativo_DevolveForbidSemLoop()
        {
            using var db = TestDbHelper.CreateContext(nameof(DashboardController_PerfilInexistenteOuInativo_DevolveForbidSemLoop));
            await SemearCenarioBaseAsync(db);
            var prof = await db.Professores.FindAsync(1);
            prof!.Ativo = false;
            await db.SaveChangesAsync();

            var um = CriarMockUserManager();
            um.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns("prof-1");

            var controller = new DashboardController(db, um.Object);
            ConfigurarController(controller, CriarPrincipal("prof-1", "ana@escola.pt", "Professor"));

            Assert.IsType<ForbidResult>(await controller.Professor());
        }

        [Fact]
        public async Task EstagiosController_EditPost_VerificaAutorizacaoAntesDeModelState()
        {
            using var db = TestDbHelper.CreateContext(nameof(EstagiosController_EditPost_VerificaAutorizacaoAntesDeModelState));
            await SemearCenarioBaseAsync(db);

            // prof-1 NÃO é Diretor de Curso
            var profUser = CriarPrincipal("prof-1", "ana@escola.pt", "Professor");
            var controller = new EstagiosController(db, new NotificacaoService(db), CriarAuditoria(db, profUser), Mock.Of<IEmailService>());
            ConfigurarController(controller, profUser);
            controller.ModelState.AddModelError("TotalHorasPrevistas", "Inválido");

            var res = await controller.Edit(1, new EstagioViewModel());
            Assert.IsType<ForbidResult>(res);
        }

        [Fact]
        public void NifValidation_RejeitaPrefixo41ComCheckDigitValidoEAceita45Valido()
        {
            // 412345676 tem dígito de controlo matematicamente válido (6), mas prefixo 41 é inválido
            Assert.False(NifValidationAttribute.EhValido("412345676"));
            // 450000001 tem prefixo oficial 45 (não residente) e check digit válido (1)
            Assert.True(NifValidationAttribute.EhValido("450000001"));
        }

        [Fact]
        public void ImportController_DescarregarTemplate_ToleraNullEGeraNifsValidos()
        {
            using var db = TestDbHelper.CreateContext(nameof(ImportController_DescarregarTemplate_ToleraNullEGeraNifsValidos));
            var um = CriarMockUserManager();
            var conta = new ContaIdentityService(um.Object, Mock.Of<ILogger<ContaIdentityService>>());
            var controller = new ImportController(
                db, um.Object, CriarAuditoria(db), Mock.Of<IEmailService>(), conta,
                Mock.Of<ILogger<ImportController>>(), Mock.Of<IWebHostEnvironment>());

            var fileAlunos = Assert.IsType<FileContentResult>(controller.DescarregarTemplate(null));
            Assert.Equal("template_alunos.xlsx", fileAlunos.FileDownloadName);
            using (var wb = new XLWorkbook(new MemoryStream(fileAlunos.FileContents)))
            {
                var nifExemplo = wb.Worksheet("Alunos").Cell(2, 4).GetString();
                Assert.True(NifValidationAttribute.EhValido(nifExemplo));
            }

            var fileProfs = Assert.IsType<FileContentResult>(controller.DescarregarTemplate("Professores"));
            Assert.Equal("template_professores.xlsx", fileProfs.FileDownloadName);
            using (var wb = new XLWorkbook(new MemoryStream(fileProfs.FileContents)))
            {
                var nifExemplo = wb.Worksheet("Professores").Cell(2, 4).GetString();
                Assert.True(NifValidationAttribute.EhValido(nifExemplo));
            }
        }

        [Fact]
        public void ImportController_AnalisarLinhaCsv_SuportaAspasESeparadoresEmbutidos()
        {
            var campos = ImportController.AnalisarLinhaCsv("\"Silva, Maria\",maria@escola.pt,912345678,123456789,\"PRG\"", ',');
            Assert.Equal(5, campos.Length);
            Assert.Equal("Silva, Maria", campos[0]);
            Assert.Equal("maria@escola.pt", campos[1]);
            Assert.Equal("PRG", campos[4]);
        }

        [Fact]
        public async Task EmailService_EnderecoInvalido_NaoLancaExcecaoERespeitaUsarSsl()
        {
            var opts = Options.Create(new EmailSettings
            {
                ServidorSmtp = "smtp.invalid.local",
                Porta = 587,
                UsarSsl = true,
                EmailRemetente = "nao-e-um-email"
            });
            var service = new EmailService(opts, Mock.Of<ILogger<EmailService>>());

            // Não deve lançar ParseException
            await service.EnviarAsync("tambem-invalido", "Teste", "<p>Olá</p>");

            Assert.Equal(SecureSocketOptions.None, EmailService.ResolverSocketOptions(false, 587));
            Assert.Equal(SecureSocketOptions.StartTls, EmailService.ResolverSocketOptions(true, 587));
            Assert.Equal(SecureSocketOptions.SslOnConnect, EmailService.ResolverSocketOptions(true, 465));
        }

        [Fact]
        public void PasswordGenerator_GaranteTodasAsClassesDeCaracteres()
        {
            for (int i = 0; i < 20; i++)
            {
                var pwd = PasswordGenerator.GerarTemporaria(16);
                Assert.Equal(16, pwd.Length);
                Assert.Contains(pwd, char.IsUpper);
                Assert.Contains(pwd, char.IsLower);
                Assert.Contains(pwd, char.IsDigit);
                Assert.Contains(pwd, c => "!@#$%".Contains(c));
            }
        }

        [Fact]
        public async Task ForcePasswordChangeMiddleware_RedirecionaApenasComClaimForaDaAllowList()
        {
            bool nextCalled = false;
            var middleware = new ForcePasswordChangeMiddleware(_ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            });

            var ctx = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim("MustChangePassword", "true") }, "TestAuth"))
            };
            ctx.Request.Path = "/Alunos";

            await middleware.InvokeAsync(ctx);
            Assert.False(nextCalled);
            Assert.Equal("/Account/ChangePassword", ctx.Response.Headers.Location.ToString());

            ctx.Request.Path = "/Account/ChangePassword";
            await middleware.InvokeAsync(ctx);
            Assert.True(nextCalled);
        }

        [Fact]
        public void TodasAsMigracoesEfCore_PossuemAtributosMigrationEDbContext()
        {
            var assembly = typeof(ApplicationDbContext).Assembly;
            var migracoes = assembly.GetTypes()
                .Where(t => t.IsSubclassOf(typeof(Migration)) && !t.IsAbstract)
                .ToList();

            Assert.NotEmpty(migracoes);
            foreach (var m in migracoes)
            {
                Assert.NotNull(m.GetCustomAttribute<MigrationAttribute>());
                Assert.NotNull(m.GetCustomAttribute<DbContextAttribute>());
            }
        }

        [Fact]
        public void IdentityManageOverrides_BloqueiamAutoEliminacaoEAlteracaoDeEmail()
        {
            var http = new DefaultHttpContext();
            var tempData = new TempDataDictionary(http, Mock.Of<ITempDataProvider>());

            var del = new DeletePersonalDataModel { TempData = tempData };
            Assert.IsType<RedirectToActionResult>(del.OnGet());
            Assert.IsType<RedirectToActionResult>(del.OnPost());

            var email = new EmailModel { TempData = tempData };
            Assert.IsType<RedirectToActionResult>(email.OnGet());
            Assert.IsType<RedirectToActionResult>(email.OnPost());

            var cp = new ChangePasswordModel();
            var redirect = Assert.IsType<RedirectToActionResult>(cp.OnGet());
            Assert.Equal("ChangePassword", redirect.ActionName);
            Assert.Equal("Account", redirect.ControllerName);
        }

        [Fact]
        public async Task AlunosController_CreateInativo_RespeitaAtivoEBloqueiaConta()
        {
            using var db = TestDbHelper.CreateContext(nameof(AlunosController_CreateInativo_RespeitaAtivoEBloqueiaConta));
            db.Cursos.Add(new Curso { Id = 1, Nome = "Programação", Codigo = "PRG", Ativo = true });
            await db.SaveChangesAsync();

            IdentityUser? criado = null;
            var um = CriarMockUserManager();
            um.Setup(x => x.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((IdentityUser?)null);
            um.Setup(x => x.CreateAsync(It.IsAny<IdentityUser>(), It.IsAny<string>()))
                .Callback<IdentityUser, string>((u, _) => criado = u)
                .ReturnsAsync(IdentityResult.Success);
            um.Setup(x => x.FindByIdAsync(It.IsAny<string>())).ReturnsAsync(() => criado);
            um.Setup(x => x.AddToRoleAsync(It.IsAny<IdentityUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
            um.Setup(x => x.AddClaimAsync(It.IsAny<IdentityUser>(), It.IsAny<Claim>())).ReturnsAsync(IdentityResult.Success);
            um.Setup(x => x.SetLockoutEnabledAsync(It.IsAny<IdentityUser>(), true)).ReturnsAsync(IdentityResult.Success);
            um.Setup(x => x.SetLockoutEndDateAsync(It.IsAny<IdentityUser>(), DateTimeOffset.MaxValue)).ReturnsAsync(IdentityResult.Success);
            um.Setup(x => x.UpdateSecurityStampAsync(It.IsAny<IdentityUser>())).ReturnsAsync(IdentityResult.Success);

            var admin = CriarPrincipal("admin-1", "admin@sgeep.pt", "Administrador");
            var conta = new ContaIdentityService(um.Object, Mock.Of<ILogger<ContaIdentityService>>());
            var controller = new AlunosController(db, um.Object, CriarAuditoria(db, admin), Mock.Of<IEmailService>(), conta);
            ConfigurarController(controller, admin);

            var res = await controller.Create(new AlunoViewModel
            {
                Nome = "Aluno Inativo",
                Email = "inativo@escola.pt",
                NIF = "123456789",
                NumeroAluno = "2026999",
                Turma = "12A",
                CursoId = 1,
                Ativo = false
            });

            Assert.IsType<RedirectToActionResult>(res);
            var aluno = await db.Alunos.SingleAsync();
            Assert.False(aluno.Ativo);
            um.Verify(x => x.SetLockoutEndDateAsync(It.IsAny<IdentityUser>(), DateTimeOffset.MaxValue), Times.Once);
            um.Verify(x => x.UpdateSecurityStampAsync(It.IsAny<IdentityUser>()), Times.Once);
        }

        [Fact]
        public async Task RegistoHorasController_Apagar_BloqueiaEmEstagioNaoAtivo()
        {
            using var db = TestDbHelper.CreateContext(nameof(RegistoHorasController_Apagar_BloqueiaEmEstagioNaoAtivo));
            var (_, _, _, _, _, _, estagio) = await SemearCenarioBaseAsync(db);
            estagio.Estado = EstadoEstagio.Cancelado;
            var registo = new RegistoHoras
            {
                EstagioId = estagio.Id,
                Data = DateOnly.FromDateTime(DateTime.Today.AddDays(-1)),
                HoraEntrada = new TimeOnly(9, 0),
                HoraSaida = new TimeOnly(17, 0),
                Estado = EstadoHoras.Pendente
            };
            db.RegistoHoras.Add(registo);
            await db.SaveChangesAsync();

            var um = CriarMockUserManager();
            um.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns("aluno-1");
            var alunoUser = CriarPrincipal("aluno-1", "a1@escola.pt", "Aluno");

            var controller = new RegistoHorasController(
                db, um.Object, new NotificacaoService(db), CriarAuditoria(db, alunoUser), Mock.Of<IEmailService>());
            ConfigurarController(controller, alunoUser);

            var res = await controller.Apagar(registo.Id);
            Assert.IsType<RedirectToActionResult>(res);
            Assert.NotNull(controller.TempData["Erro"]);
            Assert.NotNull(await db.RegistoHoras.FindAsync(registo.Id));
        }
    }
}
