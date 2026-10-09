using Bmp.Application;
using Bmp.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

// AR-2: runs as a Windows Service, not inside IIS.
builder.Services.AddWindowsService(options => options.ServiceName = "BMP Jobs");
builder.Services.AddApplication().AddInfrastructure(builder.Configuration);

builder.Services.AddHostedService<Bmp.Jobs.OnlinePaymentWorker>();
builder.Services.AddHostedService<Bmp.Jobs.ApiHousekeepingWorker>();

var host = builder.Build();
host.Run();
