# Image of the published API server. The build context is the folder dotnet publish wrote:
#
#     dotnet publish src/FellowshipAnalyzer/FellowshipAnalyzer.Api.Server -c Release -o publish/api-server
#     docker build -f src/FellowshipAnalyzer/FellowshipAnalyzer.Api.Server/Dockerfile publish/api-server
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY . ./
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "FellowshipAnalyzer.Api.Server.dll"]
