using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using CodeVerifier.Gateway;
using CodeVerifier.Models;
using CodeVerifier.Queue;
using CodeVerifier.Verification;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient<ViberSender>((sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<ViberOptions>>().Value;
    client.BaseAddress = new Uri(opts.BaseUrl);
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opts.Token);
});

builder.Services.AddKeyedTransient<IMessageSender>("viber", (sp, _) => sp.GetRequiredService<ViberSender>());
builder.Services.AddKeyedTransient<IMessageSender, EmailSender>("email");
builder.Services.AddHostedService<DeliveryService>();

builder.Services.AddOptions<GatewayOptions>()
    .BindConfiguration("TelegramGateway")
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<ViberOptions>()
    .BindConfiguration(ViberOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<EmailOptions>()
    .BindConfiguration(EmailOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<QueueOptions>()
    .BindConfiguration(QueueOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite("Data Source=codes.db"));
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

builder.Services.AddHttpClient<GatewayClient>((services, http) =>
{
    var options = services.GetRequiredService<IOptions<GatewayOptions>>().Value;
    http.BaseAddress = new Uri(options.BaseUrl);
    http.DefaultRequestHeaders.Authorization = new("Bearer", options.Token);
    http.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapGet("/messages", async (AppDbContext db, CancellationToken ct) =>
    await db.OutgoingMessages
        .OrderByDescending(m => m.Id)
        .Select(m => new { m.Id, m.Channel, m.Status, m.Attempts, m.LastError })
        .ToListAsync(ct));

using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapVerification();
app.MapGatewayReports();

app.Run();