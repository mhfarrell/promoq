# Kubernetes skeleton

**Not how ProMoq runs.** The app runs with Docker Compose (`compose.yaml` at the repo root). These manifests show how the same image would move to Kubernetes, and they're validated in CI so they don't rot. Nothing here is deployed, which keeps running costs at zero.

## What's here
| File | What it is |
|---|---|
| `namespace.yaml` | `promoq` namespace |
| `configmap.yaml` | Non-secret settings (environment, Claude and Voyage AI providers and models, embedding size) |
| `secret.example.yaml` | Shape of the secret (database password, Claude and Voyage AI keys). **Example only**: create the real one with `kubectl create secret`, never commit it |
| `web.yaml` | Web app Deployment and Service: one replica, probes, resource limits, non-root, read-only root filesystem |
| `postgres.yaml` | Postgres (pgvector) StatefulSet with a persistent volume, plus a headless Service |
| `ingress.yaml` | Ingress with WebSocket-friendly timeouts (Blazor Server uses a persistent SignalR connection) |
| `kustomization.yaml` | Ties them together: `kubectl apply -k deploy/k8s` |

## Trying it locally
Every command names the kind context explicitly, so nothing lands on whatever cluster your kubeconfig currently points at.

```sh
kind create cluster --name promoq
docker build -f deploy/docker/Dockerfile -t promoq-web:local .
kind load docker-image promoq-web:local --name promoq
K="kubectl --context kind-promoq"
$K create namespace promoq
$K -n promoq create secret generic promoq-secrets \
  --from-literal=POSTGRES_PASSWORD=<choose-one> --from-literal=LLM_API_KEY= --from-literal=VOYAGE_API_KEY=
$K apply -k deploy/k8s
$K -n promoq port-forward svc/promoq-web 8080:80
kind delete cluster --name promoq   # when done
```

## What production would still need
- **More than one replica:** Blazor Server keeps per-user state in memory, so it needs sticky sessions (or Azure SignalR) and shared Data Protection keys.
- **Data Protection keys:** with a read-only root filesystem, keys live only in memory, so a pod restart drops Blazor circuits and invalidates antiforgery tokens. Persist them (database or a mounted volume) before relying on restarts.
- **Database:** a managed Postgres instead of the in-cluster StatefulSet, with backups.
- **Secrets:** an external secret store (e.g. Key Vault via External Secrets) instead of hand-made Secrets.
- **Migrations:** an EF Core migration Job before rollout, rather than migrating at startup.
- **TLS:** cert-manager on the Ingress.
