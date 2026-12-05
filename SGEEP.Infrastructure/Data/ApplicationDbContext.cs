using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SGEEP.Core.Entities;

namespace SGEEP.Infrastructure.Data
{
    public class ApplicationDbContext : IdentityDbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Curso> Cursos { get; set; }
        public DbSet<Aluno> Alunos { get; set; }
        public DbSet<Professor> Professores { get; set; }
        public DbSet<Empresa> Empresas { get; set; }
        public DbSet<Estagio> Estagios { get; set; }
        public DbSet<RegistoHoras> RegistoHoras { get; set; }
        public DbSet<Relatorio> Relatorios { get; set; }
        public DbSet<Avaliacao> Avaliacoes { get; set; }
        public DbSet<Notificacao> Notificacoes { get; set; }
        public DbSet<RegistoAuditoria> RegistosAuditoria { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // Professor → Estágios (1:N) — soft-delete via Ativo, impedir cascade acidental
            builder.Entity<Professor>()
                .HasMany(p => p.Estagios)
                .WithOne(e => e.Professor)
                .HasForeignKey(e => e.ProfessorId)
                .OnDelete(DeleteBehavior.Restrict);

            // Empresa → Estágios (1:N)
            builder.Entity<Empresa>()
                .HasMany(e => e.Estagios)
                .WithOne(e => e.Empresa)
                .HasForeignKey(e => e.EmpresaId)
                .OnDelete(DeleteBehavior.Restrict);

            // Estágio → RegistoHoras (1:N)
            builder.Entity<Estagio>()
                .HasMany(e => e.RegistoHoras)
                .WithOne(r => r.Estagio)
                .HasForeignKey(r => r.EstagioId);

            // Estágio → Relatórios (1:N)
            builder.Entity<Estagio>()
                .HasMany(e => e.Relatorios)
                .WithOne(r => r.Estagio)
                .HasForeignKey(r => r.EstagioId);

            // Estágio → Avaliação (1:1)
            builder.Entity<Estagio>()
                .HasOne(e => e.Avaliacao)
                .WithOne(a => a.Estagio)
                .HasForeignKey<Avaliacao>(a => a.EstagioId);

            // Curso → Alunos (1:N)
            builder.Entity<Curso>()
                .HasMany(c => c.Alunos)
                .WithOne(a => a.Curso)
                .HasForeignKey(a => a.CursoId)
                .OnDelete(DeleteBehavior.Restrict);

            // Curso → Professores (1:N)
            builder.Entity<Curso>()
                .HasMany(c => c.Professores)
                .WithOne(p => p.Curso)
                .HasForeignKey(p => p.CursoId)
                .OnDelete(DeleteBehavior.Restrict);

            // Empresa - NIF único
            builder.Entity<Empresa>()
                .HasIndex(e => e.NIF)
                .IsUnique();

            // Aluno - NIF e número de aluno únicos
            builder.Entity<Aluno>()
                .HasIndex(a => a.NIF)
                .IsUnique();
            builder.Entity<Aluno>()
                .HasIndex(a => a.NumeroAluno)
                .IsUnique();

            // Professor - NIF único
            builder.Entity<Professor>()
                .HasIndex(p => p.NIF)
                .IsUnique();

            // Índices em colunas usadas nas verificações de identidade/autorização
            builder.Entity<Professor>()
                .HasIndex(p => p.Email);
            builder.Entity<Professor>()
                .HasIndex(p => p.ApplicationUserId);

            builder.Entity<Aluno>()
                .HasIndex(a => a.ApplicationUserId);

            builder.Entity<Empresa>()
                .HasIndex(e => e.ApplicationUserId);

            // Auditoria: alinhado com a migração AdicionarRegistoAuditoria
            builder.Entity<RegistoAuditoria>()
                .HasIndex(r => r.DataHora);
            builder.Entity<RegistoAuditoria>()
                .HasIndex(r => r.ApplicationUserId);

            // Notificações: lookup + ordering por utilizador (composite, DataCriacao
            // descendente para servir o "últimas N" diretamente do índice).
            builder.Entity<Notificacao>()
                .HasIndex(n => new { n.ApplicationUserId, n.DataCriacao })
                .IsDescending(false, true)
                .HasDatabaseName("IX_Notificacoes_User_Data");

            // RegistoHoras: queries por estágio + range de datas (Estagios.Edit
            // verifica registos fora do período antes de alterar datas).
            builder.Entity<RegistoHoras>()
                .HasIndex(r => new { r.EstagioId, r.Data })
                .HasDatabaseName("IX_RegistoHoras_Estagio_Data");

            // Relação explícita Aluno → Estágios (sem shadow property AlunoId1)
            builder.Entity<Estagio>()
                .HasOne(e => e.Aluno)
                .WithMany(a => a.Estagios)
                .HasForeignKey(e => e.AlunoId)
                .OnDelete(DeleteBehavior.Restrict);

            // Seed dos 8 cursos
            builder.Entity<Curso>().HasData(
                new Curso { Id = 1, Nome = "Programador/a de Informática", Codigo = "PRG", Ativo = true },
                new Curso { Id = 2, Nome = "Técnico de Audiovisuais", Codigo = "TAV", Ativo = true },
                new Curso { Id = 3, Nome = "Técnico de Desporto", Codigo = "TD", Ativo = true },
                new Curso { Id = 4, Nome = "Técnico de Eletrónica, Automação e Computadores", Codigo = "TEA", Ativo = true },
                new Curso { Id = 5, Nome = "Técnico de Mecatrónica Automóvel", Codigo = "TMA", Ativo = true },
                new Curso { Id = 6, Nome = "Técnico de Turismo", Codigo = "TUR", Ativo = true },
                new Curso { Id = 7, Nome = "Técnico/a de Ação Educativa", Codigo = "TAE", Ativo = true },
                new Curso { Id = 8, Nome = "Técnico/a de Informática – Sistemas", Codigo = "TIS", Ativo = true }
            );
        }
    }
}