using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Transportacion.Migraciones
{
    /// <inheritdoc />
    public partial class ConvenioYGeneroPermisionario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Convenio",
                table: "Permisionarios",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Genero",
                table: "Permisionarios",
                type: "character varying(6)",
                maxLength: 6,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Convenio",
                table: "Permisionarios");

            migrationBuilder.DropColumn(
                name: "Genero",
                table: "Permisionarios");
        }
    }
}
