var builder = DistributedApplication.CreateBuilder(args);

// The API reads its own connection string, so it behaves the same with or without Aspire.
builder.AddProject<Projects.Pwms_Api>("api")
    .WithHttpHealthCheck("/health/live")
    .WithUrlForEndpoint("https", url => url.Url = "/scalar");

builder.Build().Run();
