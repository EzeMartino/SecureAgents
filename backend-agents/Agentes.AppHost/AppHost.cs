using Aspire.Hosting.ApplicationModel;

// Agentes.AppHost/Program.cs
var builder = DistributedApplication.CreateBuilder(args);

// 1. Configure the DB (Docker)
// Aspire will automatically start a PostgreSQL container in the background.

var dbServer = builder.AddPostgres("postgres-server")
    .WithImage("pgvector/pgvector")
    .WithImageTag("pg16")
    .AddDatabase("AgentsDB");

// 2. Configure the Backend (C#)
// We use WithReference to automatically inject the DB connection string into the backend.
var backend = builder.AddProject<Projects.Agents_Backend>("agents-backend")
    .WithReference(dbServer);

// 3. Configure the Frontend (React/TypeScript)
// We point to the folder of your frontend and tell it to run the "dev" script.
var frontend = builder.AddNpmApp("agents-frontend", "../../frontend-agents", "dev")
    .WithReference(backend)
    .WithEnvironment("VITE_API_URL", backend.GetEndpoint("http")); // We pass the dynamic URL of the backend
builder.Build().Run();
