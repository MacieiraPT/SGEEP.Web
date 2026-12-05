using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGEEP.Infrastructure.Migrations
{
    /// <summary>
    /// Migração corretiva idempotente:
    /// 1. Aplica de forma segura as alterações da antiga migração
    ///    20260314000000_CorrigirNifUnicoERemoverAlunoId1 (que não tinha
    ///    ficheiro .Designer.cs / atributo [Migration] e era ignorada pelo EF).
    /// 2. Adiciona índice único em Alunos.NumeroAluno.
    /// 3. Recria IX_Notificacoes_User_Data com DataCriacao DESC.
    /// 4. Altera DeleteBehavior das FKs principais para RESTRICT (evita cascade acidental).
    /// </summary>
    public partial class CorrigirEsquemaEIndices : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Remover FK/índice/coluna fantasma AlunoId1 caso ainda existam
            migrationBuilder.Sql("""
                ALTER TABLE "Estagios" DROP CONSTRAINT IF EXISTS "FK_Estagios_Alunos_AlunoId1";
                DROP INDEX IF EXISTS "IX_Estagios_AlunoId1";
                ALTER TABLE "Estagios" DROP COLUMN IF EXISTS "AlunoId1";
                """);

            // 2. Garantir índices únicos de NIF (Alunos e Professores) e NumeroAluno
            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Alunos_NIF" ON "Alunos" ("NIF");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Professores_NIF" ON "Professores" ("NIF");
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Alunos_NumeroAluno" ON "Alunos" ("NumeroAluno");
                """);

            // 3. Recriar IX_Notificacoes_User_Data com DataCriacao descendente
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS "IX_Notificacoes_User_Data";
                CREATE INDEX "IX_Notificacoes_User_Data" ON "Notificacoes" ("ApplicationUserId", "DataCriacao" DESC);
                """);

            // 4. Alterar FKs principais de CASCADE para RESTRICT
            migrationBuilder.DropForeignKey(name: "FK_Alunos_Cursos_CursoId", table: "Alunos");
            migrationBuilder.DropForeignKey(name: "FK_Professores_Cursos_CursoId", table: "Professores");
            migrationBuilder.DropForeignKey(name: "FK_Estagios_Alunos_AlunoId", table: "Estagios");
            migrationBuilder.DropForeignKey(name: "FK_Estagios_Empresas_EmpresaId", table: "Estagios");
            migrationBuilder.DropForeignKey(name: "FK_Estagios_Professores_ProfessorId", table: "Estagios");

            migrationBuilder.AddForeignKey(
                name: "FK_Alunos_Cursos_CursoId",
                table: "Alunos",
                column: "CursoId",
                principalTable: "Cursos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Professores_Cursos_CursoId",
                table: "Professores",
                column: "CursoId",
                principalTable: "Cursos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Estagios_Alunos_AlunoId",
                table: "Estagios",
                column: "AlunoId",
                principalTable: "Alunos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Estagios_Empresas_EmpresaId",
                table: "Estagios",
                column: "EmpresaId",
                principalTable: "Empresas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Estagios_Professores_ProfessorId",
                table: "Estagios",
                column: "ProfessorId",
                principalTable: "Professores",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_Alunos_Cursos_CursoId", table: "Alunos");
            migrationBuilder.DropForeignKey(name: "FK_Professores_Cursos_CursoId", table: "Professores");
            migrationBuilder.DropForeignKey(name: "FK_Estagios_Alunos_AlunoId", table: "Estagios");
            migrationBuilder.DropForeignKey(name: "FK_Estagios_Empresas_EmpresaId", table: "Estagios");
            migrationBuilder.DropForeignKey(name: "FK_Estagios_Professores_ProfessorId", table: "Estagios");

            migrationBuilder.AddForeignKey(
                name: "FK_Alunos_Cursos_CursoId",
                table: "Alunos",
                column: "CursoId",
                principalTable: "Cursos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Professores_Cursos_CursoId",
                table: "Professores",
                column: "CursoId",
                principalTable: "Cursos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Estagios_Alunos_AlunoId",
                table: "Estagios",
                column: "AlunoId",
                principalTable: "Alunos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Estagios_Empresas_EmpresaId",
                table: "Estagios",
                column: "EmpresaId",
                principalTable: "Empresas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Estagios_Professores_ProfessorId",
                table: "Estagios",
                column: "ProfessorId",
                principalTable: "Professores",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS "IX_Notificacoes_User_Data";
                CREATE INDEX "IX_Notificacoes_User_Data" ON "Notificacoes" ("ApplicationUserId", "DataCriacao");
                DROP INDEX IF EXISTS "IX_Alunos_NumeroAluno";
                """);
        }
    }
}
