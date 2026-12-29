FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY src/Finbot.sln ./
COPY src/Finbot.Core/Finbot.Core.csproj Finbot.Core/
COPY src/Finbot.Data/Finbot.Data.csproj Finbot.Data/
COPY src/Finbot.Service/Finbot.Service.csproj Finbot.Service/
COPY src/Finbot.Tests/Finbot.Tests.csproj Finbot.Tests/
RUN dotnet restore Finbot.sln
COPY src/ ./

FROM build AS tests
ENTRYPOINT ["dotnet", "test", "Finbot.sln", "--configuration", "Release", "--no-restore"]

FROM build AS publish
RUN dotnet publish Finbot.Service/Finbot.Service.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/runtime:11.0 AS runtime
USER root
RUN mkdir -p /data && chown app:app /data
WORKDIR /app
COPY --from=publish /out/ ./
USER $APP_UID
ENV database__name=/data/finbot.db
ENTRYPOINT ["dotnet", "Finbot.Service.dll"]
