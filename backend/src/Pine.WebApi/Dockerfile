FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Pine.WebApi/Pine.WebApi.csproj -c Release -o /out
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://0.0.0.0:80
EXPOSE 80
RUN mkdir -p /media && chown $APP_UID:$APP_UID /media
USER $APP_UID
ENTRYPOINT ["dotnet", "Pine.WebApi.dll"]
