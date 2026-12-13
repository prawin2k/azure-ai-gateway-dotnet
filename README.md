# Azure AI Gateway from .NET: call, swap models, fail over

Sample code for Part 3 of my Azure AI Gateway blog series:
[Azure AI Gateway – Call It from .NET, Swap Models and Fail Over](https://praveenkumarsreeram.com/?p=15965).

A .NET 10 console app that calls an Azure AI Gateway model alias with the OpenAI .NET SDK
(Microsoft Entra ID or a gateway API key) and runs a Microsoft Agent Framework agent with a tool through the gateway.
The app always sends the same alias name, so you can swap the model or add failover in the gateway without changing the code.

## Prerequisites

- An Azure AI Gateway with a model alias (see Part 2 of the series)
- The **AI Gateway Models User** role on the alias, for Entra ID calls
- .NET 10 SDK and `az login` (used by `DefaultAzureCredential`)

## Configure

| Variable | Value |
|---|---|
| `AIGW_ENDPOINT` | `https://<gateway host name>/default/models/openai/v1` |
| `AIGW_MODEL` | The alias name, default `chat` |
| `AIGW_API_KEY` | Optional. A gateway runtime key. If not set, Entra ID is used. Never commit it. |
| `AIGW_NO_RETRY` | Optional. `1` switches off the OpenAI SDK's own retries, to see raw 429s |

```powershell
$env:AIGW_ENDPOINT = "https://<host name>/default/models/openai/v1"
$env:AIGW_MODEL = "chat"
```

## Run

```powershell
dotnet run -- call       # one chat completion, prints the served model (x-ms-served-model)
dotnet run -- agent      # CostHelper agent with a local tool, through the gateway
dotnet run -- burst 12   # 12 quick calls: status and served model for each
```

## Alias commands used in the article

```powershell
# Swap the model behind the alias (replaces the backend list)
az aigateway model-alias set -g <rg> --gateway-name <gateway> --name chat `
  --backend-model resource-id=foundry-models/gpt-5-nano

# Two backends with priority (lower = preferred)
az aigateway model-alias set -g <rg> --gateway-name <gateway> --name chat `
  --backend-model resource-id=foundry-models/gpt-5-nano priority=0 weight=1 `
  --backend-model resource-id=foundry-models/gpt-5-mini priority=1 weight=1

# Failover on 429
az aigateway model-alias set -g <rg> --gateway-name <gateway> --name chat `
  --max-retry-attempts 2 `
  --failure when="@cel(response != null && response.status_code == 429)" exclude-for=PT30S
```

## Notes

- `new ChatClient(model, BearerTokenPolicy, options)` is marked experimental in OpenAI 2.15.0, so the project suppresses `OPENAI001`.
- Token scope: `https://ai.gateway.azure.com/.default`.
- Tested on 13 Dec 2026 with OpenAI 2.15.0, Microsoft.Agents.AI.OpenAI 1.29.0 and Azure.Identity 1.21.0.
