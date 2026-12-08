# Builds the Game Night API into a small runtime image.
#
#   docker build -t game-night-api .
#   docker run -p 8080:8080 -e Cors__Origins__0=http://localhost:5173 game-night-api
#
# The web client is NOT in this image. It is a static site and ships separately.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, on project files alone, so Docker can cache the packages
# until a dependency actually changes.
COPY Directory.Build.props ./
COPY src/GameNight.Domain/GameNight.Domain.csproj src/GameNight.Domain/
COPY src/GameNight.Application/GameNight.Application.csproj src/GameNight.Application/
COPY src/GameNight.Api/GameNight.Api.csproj src/GameNight.Api/
RUN dotnet restore src/GameNight.Api/GameNight.Api.csproj

COPY src/GameNight.Domain src/GameNight.Domain
COPY src/GameNight.Application src/GameNight.Application
COPY src/GameNight.Api src/GameNight.Api
RUN dotnet publish src/GameNight.Api/GameNight.Api.csproj \
    -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# The .NET images listen on 8080 and run as a non-root user by default.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "GameNight.Api.dll"]
