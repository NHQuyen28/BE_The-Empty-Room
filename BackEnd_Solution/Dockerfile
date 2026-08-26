FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY ["TheEmptyRoom.CoreAPI/TheEmptyRoom.CoreAPI.csproj", "TheEmptyRoom.CoreAPI/"]
COPY ["TheEmptyRoom.Infrastructure/TheEmptyRoom.Infrastructure.csproj", "TheEmptyRoom.Infrastructure/"]
RUN dotnet restore "TheEmptyRoom.CoreAPI/TheEmptyRoom.CoreAPI.csproj"

COPY . .
WORKDIR "/app/TheEmptyRoom.CoreAPI"
RUN dotnet publish "TheEmptyRoom.CoreAPI.csproj" -c Release -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "TheEmptyRoom.CoreAPI.dll"]