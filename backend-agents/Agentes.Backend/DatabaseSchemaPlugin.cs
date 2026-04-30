using Npgsql;
using System.ComponentModel;
using Microsoft.SemanticKernel;

public class DatabaseSchemaPlugin
{
    private readonly string _connectionString;

    public DatabaseSchemaPlugin(string connectionString)
    {
        _connectionString = connectionString;
    }

    // The attribute KernelFunction exposes this function to the AI.
    // The Description is VITAL: it's what GTP reads to know when to use this tool.
    [KernelFunction("GetDatabaseSchema")]
    [Description("Retrieves the schema (table names and column details) for allowed tables in the PostgreSQL database.")]
    public async Task<string> GetDatabaseSchemaAsync()
    {
        // Guardrail: We DON't expose the complete DB, only the tables that are safe
        string[] allowedTables = { "users", "transactions" };
        string schemaInfo = "Database Schema:\n";

        using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        foreach (var table in allowedTables)
        {
            schemaInfo += $"\nTable: {table}\nColumns:\n";

            // Safe query to read the schema in PostgreSQL
            var sql = @"
                SELECT column_name, data_type 
                FROM information_schema.columns 
                WHERE table_name = @tableName;";

            using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("tableName", table);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                schemaInfo += $"- {reader.GetString(0)} ({reader.GetString(1)})\n";
            }
        }

        return schemaInfo;
    }
}