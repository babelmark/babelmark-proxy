# babelmark-proxy

This is the proxy server that is powering [babelmark3](https://babelmark.github.io)

## Internals

- The server is an ASP.NET Core minimal API on .NET 11.
- The server is responsible for accepting a request on `/api/get?text=XXX` (the text is truncated to 1000 characters) and dispatching the request to all the registered Markdown servers.
- The results are streamed as soon as they are available: one JSON object per Markdown implementation, each followed by an empty line.
- The [babelmark-registry](https://github.com/babelmark/babelmark-registry) is checked every 1 hour to refresh the list if it changed. The URLs of the registry that don't start with `http` are encrypted with a passphrase.
- The server is randomizing the query so that back-end server latency is not ordered.
- The JavaScript implementations of the registry (`js:commonmark.js`, `js:markdown-it`) run in the server with [Jint](https://github.com/sebastienros/jint). Their libraries are the browser bundles of their npm packages, embedded from [src/BabelMark/JavaScript](src/BabelMark/JavaScript) with their license: to update one, replace its file and its version in [JavaScriptRenderer.cs](src/BabelMark/JavaScriptRenderer.cs).
- A Markdown server that doesn't answer within 15 seconds is reported with an error, and each client IP address can make 20 requests per minute (status 429 beyond).
- `/health` is the health check endpoint.

## Configuration

| Setting | Description |
| --- | --- |
| `BABELMARK_PASSPHRASE` | Passphrase that decrypts the URLs of the registry. Without it, the encrypted entries are skipped. For local development: `dotnet user-secrets set BABELMARK_PASSPHRASE <passphrase> --project src/BabelMark` |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Enables Azure Monitor (Application Insights) with OpenTelemetry. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | Set to `true` behind a reverse proxy that is not IIS, so that the rate limit sees the IP address of the client. |
| `BabelMark__*` | The other settings of [BabelMarkOptions](src/BabelMark/BabelMarkOptions.cs), such as `BabelMark__AllowedOrigins__0` (CORS) or `BabelMark__RateLimitPermits`. |

## Build

```
cd src
dotnet build
dotnet test
dotnet run --project BabelMark
```

`EncryptApp` encodes or decodes the URLs of the registry: `dotnet run --project EncryptApp -- <passphrase> decode|encode [url]`.

## Deployment

Pushing a version tag deploys the server to Azure App Service, after the build and the tests:

```
git tag v1.0.0
git push origin v1.0.0
```

The published server is portable: it runs on a Windows or a Linux App Service with the .NET 11 stack. The CI signs in to Azure with OpenID Connect, as a managed identity allowed to deploy only this App Service. To set it up once (the commands use bash syntax, with the names of the current deployment, in the Visual Studio Enterprise subscription):

```bash
# The identity that GitHub Actions signs in as, from the production environment of this repository
az identity create -g new_resource_group -n babelmark-github-deploy
az identity federated-credential create -g new_resource_group --identity-name babelmark-github-deploy -n github-production \
  --issuer https://token.actions.githubusercontent.com \
  --subject repo:babelmark/babelmark-proxy:environment:production \
  --audiences api://AzureADTokenExchange
az role assignment create --role "Website Contributor" --assignee-principal-type ServicePrincipal \
  --assignee-object-id $(az identity show -g new_resource_group -n babelmark-github-deploy --query principalId -o tsv) \
  --scope $(az webapp show -g new_resource_group -n babelmark --query id -o tsv)

# Its identifiers, as secrets of the production environment
gh api -X PUT repos/babelmark/babelmark-proxy/environments/production
gh secret set AZURE_CLIENT_ID --env production --body $(az identity show -g new_resource_group -n babelmark-github-deploy --query clientId -o tsv)
gh secret set AZURE_TENANT_ID --env production --body $(az account show --query tenantId -o tsv)
gh secret set AZURE_SUBSCRIPTION_ID --env production --body $(az account show --query id -o tsv)
```

- The repository variable `AZURE_WEBAPP_NAME` deploys to another App Service than `babelmark`, such as a new Linux one (an App Service can't change its OS). The [babelmark3 page](https://github.com/babelmark/babelmark.github.io) calls `babelmark.azurewebsites.net`: update it when the name changes.
- The App Service has the app setting `WEBSITE_RUN_FROM_PACKAGE=1`: a deployment replaces the whole server at once, instead of failing on the files that a Windows server locks. After changing this setting, wait for the restart of the App Service before deploying: a deployment during the restart doesn't reach `data/SitePackages`, and the server doesn't start.
- The deployment rules of the production environment (GitHub settings) can restrict it to the `v*` tags or require an approval.

## License

This software is released under the [BSD-Clause 2 license](https://github.com/babelmark/babelmark-proxy/blob/master/license.txt).

## Author

Alexandre MUTEL aka [xoofx](https://xoofx.github.io)
