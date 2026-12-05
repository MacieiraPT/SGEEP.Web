namespace SGEEP.Web.Services
{
    public interface IEmailService
    {
        bool EstaConfigurado { get; }
        Task EnviarAsync(string destinatario, string assunto, string corpo);
        Task EnviarAsync(IEnumerable<string> destinatarios, string assunto, string corpo);
    }
}
