# Build and test in the SDK image; the image is only produced if the tests pass.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet test -c Release \
 && dotnet publish src/RateLimiter.Api -c Release -o /app --no-build

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Non-root user provided by the official .NET images.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "RateLimiter.Api.dll"]
