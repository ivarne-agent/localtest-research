# The Fiks IO fake (src/FiksIO.Fake): JIT on the ASP.NET runtime, not Native AOT, because the KS libraries it reuses
# (KS.Fiks.IO.Client 8.0.2 with BouncyCastle, Newtonsoft.Json, RabbitMQ.Client; KS.Fiks.Arkiv.Models.V1 with
# XmlSerializer) are not trimmable. Build context: this folder (localtest/components/fiks-io).
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY src/FiksIO.Fake/FiksIO.Fake.csproj src/FiksIO.Fake/
# localtest: the sandbox's TLS-intercepting proxy needs its CA for the restore (absent in CI); never persisted with ENV.
RUN if [ -r /run/agent/tls/ca-bundle.pem ]; then export SSL_CERT_FILE=/run/agent/tls/ca-bundle.pem; fi; \
    dotnet restore src/FiksIO.Fake/FiksIO.Fake.csproj
COPY src/FiksIO.Fake/ src/FiksIO.Fake/
RUN dotnet publish src/FiksIO.Fake/FiksIO.Fake.csproj -c Release --no-restore -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS final
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    FiksIO__AccountsFile=/etc/fiks-io/accounts.json
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "FiksIO.Fake.dll"]
