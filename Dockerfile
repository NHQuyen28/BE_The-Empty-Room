# ==========================================
# DOCKERFILE FOR BACKEND (.NET 10)
# ==========================================
FROM mcr.microsoft.com/dotnet/sdk:10.0-preview AS build
WORKDIR /src

# Copy backend solution source files
COPY BackEnd_Solution/ ./BackEnd_Solution/

# Restore dependencies
RUN dotnet restore BackEnd_Solution/TheEmptyRoom.slnx || dotnet restore BackEnd_Solution/TheEmptyRoom.CoreAPI/TheEmptyRoom.CoreAPI.csproj

# Publish release build
RUN dotnet publish BackEnd_Solution/TheEmptyRoom.CoreAPI/TheEmptyRoom.CoreAPI.csproj -c Release -o /app/publish /p:UseAppHost=false

# ==========================================
# RUNTIME STAGE
# ==========================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0-preview AS runtime
WORKDIR /app

COPY --from=build /app/publish ./

# Render assigns port dynamically via PORT environment variable
ENV ASPNETCORE_URLS=http://0.0.0.0:10000
EXPOSE 10000

ENTRYPOINT ["dotnet", "TheEmptyRoom.CoreAPI.dll"]
