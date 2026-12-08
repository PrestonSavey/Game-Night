# Hosting Game Night for free

A plan for putting Game Night online so friends and family can join from their own phones,
using free tiers only. Commands are for Windows PowerShell.

## Shape of the deployment

```
phones ──https──▶ Static Web Apps (React client)
   │
   └────wss────▶ Azure Container Apps (API + SignalR hub, ONE instance)
                       ▲
                       └── image from GitHub Container Registry (built by CI)
```

**One rule drives everything:** lobbies live in memory inside the API process (see
`InMemorySessionStore`). So the API must run as **exactly one instance**, and a restart or
redeploy ends any game in progress. That is fine for a few friends, and it is why the
container app is capped at one replica.

## Costs and limits

- **Container Apps:** the free grant per subscription per month is 180,000 vCPU-seconds,
  360,000 GiB-seconds and 2 million requests. A 0.25 vCPU / 0.5 GiB container is about 200
  active hours a month inside that grant. Check the current numbers on the Azure pricing page.
- **Static Web Apps (Free plan):** 100 GB bandwidth a month and 2 custom domains.
- **GitHub Container Registry:** free for public images. This is why the image is pushed
  there and not to Azure Container Registry, which is a paid service.
- Azure needs a credit card on file even for free grants. **Set a budget alert** (step 0).

## Step 0 - Azure account and safety net

1. Create an Azure account at https://azure.microsoft.com/free if you do not have one.
2. In the portal open **Cost Management + Billing > Budgets > Add**. Create a monthly budget
   of $5 with an email alert at 80%.
3. Install the Azure CLI (`winget install Microsoft.AzureCLI`), then open a new PowerShell:

```powershell
az login
az extension add --name containerapp --upgrade
az provider register --namespace Microsoft.App
az provider register --namespace Microsoft.OperationalInsights
```

## Step 1 - Publish the API image

1. Merge the `hosting-setup` pull request into `main`. The **CI** workflow runs the tests,
   builds the client, and pushes `ghcr.io/prestonsavey/game-night-api:latest`.
   Watch it in the repo's **Actions** tab.
2. New GitHub packages are private. Open your GitHub profile > **Packages** >
   `game-night-api` > **Package settings** > **Change visibility** > **Public**.
   Container Apps can then pull the image without credentials.

## Step 2 - Create the API in Container Apps

Generate a signing key for rejoin tokens (keep it out of the repo). 33 bytes is deliberate:
it encodes to base64 with no trailing `=`, which keeps the Azure CLI's `name=value` parsing
simple.

```powershell
$bytes = New-Object byte[] 33
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$key = [Convert]::ToBase64String($bytes)
```

Create the environment and the app. `--logs-destination none` skips creating a Log Analytics
workspace; remove it if you want logs in Azure (they are free up to a limit, but it is one more
thing to watch).

```powershell
az group create --name gamenight-rg --location eastus

az containerapp env create `
  --name gamenight-env --resource-group gamenight-rg --location eastus `
  --logs-destination none

az containerapp create `
  --name gamenight-api --resource-group gamenight-rg --environment gamenight-env `
  --image ghcr.io/prestonsavey/game-night-api:latest `
  --target-port 8080 --ingress external `
  --cpu 0.25 --memory 0.5Gi `
  --min-replicas 0 --max-replicas 1 `
  --secrets "rejoin-key=$key" `
  --env-vars "RejoinTokens__Key=secretref:rejoin-key" "Cors__Origins__0=http://localhost:5173"
```

Get the API address and check it:

```powershell
az containerapp show --name gamenight-api --resource-group gamenight-rg `
  --query properties.configuration.ingress.fqdn -o tsv
```

Open `https://<that address>/healthz`. You should see `{"status":"ok"}`. The first request after
idle takes a few seconds while the container starts (it scales to zero).

## Step 3 - Deploy the client

1. In the Azure portal create a **Static Web App**: Free plan, source **GitHub**, this repo,
   branch `main`. Build preset **Custom**: app location `/src/gamenight.web`, output
   location `dist`, no API.
2. Azure commits a workflow file to `.github/workflows/`. Open it and add the API address to
   the build step so Vite bakes it into the client:

   ```yaml
   env:
     VITE_API_URL: https://<your API address from step 2>
   ```

3. Commit that change. When the workflow finishes, the portal shows your site address
   (`https://<name>.azurestaticapps.net`).

(Prefer Vercel? Import the repo, set the root directory to `src/gamenight.web`, and add
`VITE_API_URL` as an environment variable. It works the same way.)

## Step 4 - Allow the client to talk to the API

The API only accepts browsers from origins it is told about. Replace the localhost entry with
your real client address:

```powershell
az containerapp update --name gamenight-api --resource-group gamenight-rg `
  --set-env-vars "Cors__Origins__0=https://<name>.azurestaticapps.net"
```

Updating creates a new revision, which restarts the API. Do it before game night, not during.

## Game night routine

Keep the server awake while you play, then let it sleep:

```powershell
# before
az containerapp update --name gamenight-api --resource-group gamenight-rg --min-replicas 1
# after
az containerapp update --name gamenight-api --resource-group gamenight-rg --min-replicas 0
```

Leave `--max-replicas 1` alone. A second instance would have its own empty set of lobbies.

## First group session checklist

- [ ] Join one lobby from 4 to 6 phones using the code
- [ ] Lock a phone mid-round, wait 30 seconds, unlock it: the seat is still yours
- [ ] Restart the API (redeploy), then reopen a phone: a signed-in seat rejoins or fails cleanly
- [ ] Host leaves mid-game: host transfers
- [ ] Two lobbies at once, with different codes
- [ ] Open the site after the API has been idle: first load is slow but works
- [ ] Local (pass-the-device) mode still works from the hosted URL

## Troubleshooting

- **Browser console says CORS error:** `Cors__Origins__0` does not exactly match the client
  address (scheme, host, no trailing slash).
- **"Cannot reach the game server":** `VITE_API_URL` was missing or wrong when the client was
  built. Fix it in the workflow and push again.
- **Image will not pull:** the package is still private (step 1.2).
- **Logs:** `az containerapp logs show --name gamenight-api --resource-group gamenight-rg --follow`
  (needs a logs destination; see step 2).

## Later

- Deploy automatically: a second workflow that runs `az containerapp update --image ...` after
  CI pushes, using GitHub's OIDC login to Azure.
- Describe all of this in Bicep under `infra/`.
- If you ever need more than one API instance, put session state in Redis and add a SignalR
  backplane. `ISessionStore` is the seam for it.
