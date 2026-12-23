# Compila y corre los tests en la imagen del SDK; la imagen final solo se genera si los tests pasan.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet test -c Release \
 && dotnet publish src/RateLimiter.Api -c Release -o /app --no-build

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Usuario sin privilegios de root que ya incluyen las imágenes oficiales de .NET.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "RateLimiter.Api.dll"]
