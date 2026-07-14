FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS base
WORKDIR /app
RUN mkdir -p /app/uploads

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY ["Document-Rag.Services/Document-Rag.Services.csproj", "Document-Rag.Services/"]
COPY ["Document-Rag.Api/Document-Rag.Api.csproj", "Document-Rag.Api/"]
RUN dotnet restore "Document-Rag.Api/Document-Rag.Api.csproj"
COPY . .
RUN dotnet publish "Document-Rag.Api/Document-Rag.Api.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Document-Rag.Api.dll"]
