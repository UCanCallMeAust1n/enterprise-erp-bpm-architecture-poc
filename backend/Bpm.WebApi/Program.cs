using Bpm.WebApi.Repositories;
using Bpm.WebApi.Workers;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddSingleton<IDbConnectionFactory, SqlConnectionFactory>();
builder.Services.AddScoped<IWorkflowRepository, WorkflowRepository>();

builder.Services.AddHttpClient("ErpClient", client =>
{
    var baseUrl = builder.Configuration["ErpService:BaseUrl"] ?? "http://localhost:5001";
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(3);
});

builder.Services.AddHostedService<OutboxDispatcherWorker>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.Run();
