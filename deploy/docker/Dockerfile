# ProMoq web app (Blazor UI + API). Build context: repository root.
#   docker build -f deploy/docker/Dockerfile -t promoq-web .

# 1. Tailwind CSS
FROM node:22-alpine AS css
WORKDIR /src
COPY src/ProMoq.Web/ ./src/ProMoq.Web/
RUN npx --yes @tailwindcss/cli@4.3.5 -i ./src/ProMoq.Web/Styles/app.css -o ./src/ProMoq.Web/wwwroot/css/app.css --minify

# 2. Restore and publish (restore is cached until project files change)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ProMoq.Web/ProMoq.Web.csproj ./src/ProMoq.Web/
RUN dotnet restore ./src/ProMoq.Web/ProMoq.Web.csproj
COPY src/ ./src/
COPY --from=css /src/src/ProMoq.Web/wwwroot/css/app.css ./src/ProMoq.Web/wwwroot/css/app.css
RUN dotnet publish ./src/ProMoq.Web/ProMoq.Web.csproj -c Release -o /app --no-restore

# 3. Runtime: ASP.NET Alpine image (small; busybox wget for health checks), non-root, port 8080
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "ProMoq.Web.dll"]
