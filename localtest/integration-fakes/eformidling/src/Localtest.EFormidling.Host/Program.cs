using Localtest.EFormidling;

// The eFormidling fake alone: listens where ASPNETCORE_URLS says (default http://127.0.0.1:0, a free port, printed at
// start) and answers GET /health. In the front door the same two lines are AddEFormidlingFake and MapEFormidlingFake.
var builder = WebApplication.CreateSlimBuilder(args);
if (string.IsNullOrEmpty(builder.Configuration["urls"]) && string.IsNullOrEmpty(builder.Configuration["ASPNETCORE_URLS"]))
{
    builder.WebHost.UseUrls("http://127.0.0.1:0");
}
builder.Services.AddEFormidlingFake();
var app = builder.Build();
app.MapGet("/health", () => "Healthy");
app.MapEFormidlingFake();
app.Run();
