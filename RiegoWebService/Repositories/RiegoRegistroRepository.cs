using MySqlConnector;
using RiegoWebService.Models;

namespace RiegoWebService.Repositories;

public sealed class RiegoRegistroRepository
{
    private readonly string _connectionString;

    public RiegoRegistroRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("MySql")
            ?? throw new InvalidOperationException("No se encontro la cadena de conexion MySql.");
    }

    public async Task<IReadOnlyList<RiegoRegistro>> GetAllAsync()
    {
        List<RiegoRegistro> registros = [];

        await using MySqlConnection connection = new(_connectionString);
        await connection.OpenAsync();

        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, contraseña, inicio, Motivo, Humedad, Distancia, Creado
            FROM riego_registros
            ORDER BY id DESC;
            """;

        await using MySqlDataReader reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            registros.Add(ReadRegistro(reader));
        }

        return registros;
    }

    public async Task<RiegoRegistro?> GetByIdAsync(int id)
    {
        await using MySqlConnection connection = new(_connectionString);
        await connection.OpenAsync();

        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, contraseña, inicio, Motivo, Humedad, Distancia, Creado
            FROM riego_registros
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        await using MySqlDataReader reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadRegistro(reader) : null;
    }

    public async Task<int> CreateAsync(RiegoRegistro registro)
    {
        await using MySqlConnection connection = new(_connectionString);
        await connection.OpenAsync();

        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO riego_registros (
                contraseña,
                inicio,
                Motivo,
                Humedad,
                Distancia
            )
            VALUES (
                @contrasena,
                @inicio,
                @Motivo,
                @Humedad,
                @Distancia
            );
            SELECT LAST_INSERT_ID();
            """;
        AddRegistroParameters(command, registro);

        object? result = await command.ExecuteScalarAsync();
        return Convert.ToInt32(result);
    }

    public async Task<bool> UpdateAsync(int id, RiegoRegistro registro)
    {
        await using MySqlConnection connection = new(_connectionString);
        await connection.OpenAsync();

        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE riego_registros
            SET contraseña = @contrasena,
                inicio = @inicio,
                Motivo = @Motivo,
                Humedad = @Humedad,
                Distancia = @Distancia
            WHERE id = @id;
            """;
        AddRegistroParameters(command, registro);
        command.Parameters.AddWithValue("@id", id);

        return await command.ExecuteNonQueryAsync() > 0;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        await using MySqlConnection connection = new(_connectionString);
        await connection.OpenAsync();

        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM riego_registros WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);

        return await command.ExecuteNonQueryAsync() > 0;
    }

    private static void AddRegistroParameters(MySqlCommand command, RiegoRegistro registro)
    {
        command.Parameters.AddWithValue("@contrasena", registro.contraseña);
        command.Parameters.AddWithValue("@inicio", registro.inicio);
        command.Parameters.AddWithValue("@Motivo", registro.Motivo);
        command.Parameters.AddWithValue("@Humedad", registro.Humedad.HasValue ? registro.Humedad.Value : DBNull.Value);
        command.Parameters.AddWithValue("@Distancia", registro.Distancia.HasValue ? registro.Distancia.Value : DBNull.Value);
    }

    private static RiegoRegistro ReadRegistro(MySqlDataReader reader)
    {
        return new RiegoRegistro
        {
            id = reader.GetInt32("id"),
            contraseña = reader.GetString("contraseña"),
            inicio = reader.GetDateTime("inicio"),
            Motivo = reader.GetString("Motivo"),
            Humedad = reader.IsDBNull(reader.GetOrdinal("Humedad"))
                ? null
                : reader.GetInt32("Humedad"),
            Distancia = reader.IsDBNull(reader.GetOrdinal("Distancia"))
                ? null
                : reader.GetInt32("Distancia"),
            Creado = reader.GetDateTime("Creado")
        };
    }
}
