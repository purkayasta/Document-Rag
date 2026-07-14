FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS base

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY ["Document-Rag.Migrator/Document-Rag.Migrator.csproj", "Document-Rag.Migrator/"]
RUN dotnet restore "Document-Rag.Migrator/Document-Rag.Migrator.csproj"
COPY . .
RUN dotnet publish "Document-Rag.Migrator/Document-Rag.Migrator.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Document-Rag.Migrator.dll"]
