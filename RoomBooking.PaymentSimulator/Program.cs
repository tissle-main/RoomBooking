using RoomBooking.PaymentSimulator;
using RoomBooking.PaymentSimulator.Endpoints.Payments;
using RoomBooking.PaymentSimulator.Endpoints.Simulation;
using Scalar.AspNetCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOptions<SimulatorOptions>()
    .BindConfiguration(SimulatorOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<PaymentStore>();
builder.Services.AddHttpClient<WebhookSender>();
if(builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddOpenApi();
}

WebApplication app = builder.Build();
app.MapDefaultEndpoints();
if(app.Environment.IsDevelopment())
{
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Payment simulator");
    });
    app.MapOpenApi();
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("Payment simulator");
    });
}

//Provider API used by Room Booking.
app.MapCreatePaymentEndpoint();
app.MapGetPaymentsEndpoint();
app.MapGetPaymentEndpoint();

//Demo commands that send webhook events. {paymentId} may be "latest".
app.MapSucceedPaymentEndpoint();
app.MapFailPaymentEndpoint();
app.MapRedeliverEventEndpoint();
app.MapLateFailPaymentEndpoint();
app.MapUnknownPaymentEndpoint();

await app.RunAsync();
