using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using SGEEP.Web.Models;

namespace SGEEP.Web.Services
{
    public class EmailService : IEmailService
    {
        private readonly EmailSettings _settings;
        private readonly ILogger<EmailService> _logger;

        public EmailService(IOptions<EmailSettings> settings, ILogger<EmailService> logger)
        {
            _settings = settings.Value;
            _logger = logger;
        }

        public bool EstaConfigurado =>
            !string.IsNullOrWhiteSpace(_settings.ServidorSmtp) &&
            !string.IsNullOrWhiteSpace(_settings.EmailRemetente);

        public async Task EnviarAsync(string destinatario, string assunto, string corpo)
        {
            await EnviarAsync(new[] { destinatario }, assunto, corpo);
        }

        public async Task EnviarAsync(IEnumerable<string> destinatarios, string assunto, string corpo)
        {
            if (string.IsNullOrWhiteSpace(_settings.ServidorSmtp))
            {
                _logger.LogWarning("Email não enviado: servidor SMTP não configurado.");
                return;
            }

            try
            {
                if (!MailboxAddress.TryParse(_settings.EmailRemetente, out var remetente))
                {
                    _logger.LogWarning("Email não enviado: endereço de remetente inválido ou vazio.");
                    return;
                }

                var mensagem = new MimeMessage();
                mensagem.From.Add(new MailboxAddress(_settings.NomeRemetente, remetente.Address));

                foreach (var dest in destinatarios)
                {
                    if (string.IsNullOrWhiteSpace(dest))
                        continue;

                    if (MailboxAddress.TryParse(dest.Trim(), out var endereco))
                        mensagem.To.Add(endereco);
                    else
                        _logger.LogWarning("Destinatário de email inválido ignorado: {Destinatario}", dest);
                }

                if (mensagem.To.Count == 0)
                {
                    _logger.LogWarning("Email não enviado: nenhum destinatário válido.");
                    return;
                }

                mensagem.Subject = assunto;
                mensagem.Body = new TextPart("html") { Text = corpo };

                // Respeitar Email:UsarSsl explicitamente — evita downgrade silencioso para texto limpo.
                var socketOptions = ResolverSocketOptions(_settings.UsarSsl, _settings.Porta);

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var cliente = new SmtpClient();
                await cliente.ConnectAsync(_settings.ServidorSmtp, _settings.Porta, socketOptions, cts.Token);

                if (!string.IsNullOrEmpty(_settings.Utilizador))
                    await cliente.AuthenticateAsync(_settings.Utilizador, _settings.Palavra, cts.Token);

                var resultado = await cliente.SendAsync(new SendRequest(mensagem), cts.Token);
                await cliente.DisconnectAsync(true, cts.Token);

                if (resultado.RejectedRecipients.Count > 0)
                {
                    _logger.LogWarning("Email enviado com destinatários rejeitados ({Rejeitados}): {Assunto}",
                        string.Join(", ", resultado.RejectedRecipients), assunto);
                }

                _logger.LogInformation("Email enviado para {Destinatarios}: {Assunto}",
                    string.Join(", ", resultado.AcceptedRecipients), assunto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro ao enviar email: {Assunto}", assunto);
            }
        }

        internal static SecureSocketOptions ResolverSocketOptions(bool usarSsl, int porta)
        {
            if (!usarSsl) return SecureSocketOptions.None;
            return porta == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        }
    }
}
