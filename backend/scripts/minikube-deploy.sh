#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
# Only the explicitly named local cluster is allowed here.
profile=pine-sprint1
minikube -p "$profile" status >/dev/null
pine_kubectl() { minikube -p "$profile" kubectl -- "$@"; }
[ -f .env ] || { echo 'Run scripts/init-env.sh first' >&2; exit 1; }
if [ "${PINE_SKIP_IMAGE_BUILD:-false}" != true ]; then
for svc in WebApi Worker Realtime; do
  case "$svc" in WebApi) image=webapi;; Worker) image=worker;; Realtime) image=realtime;; esac
  minikube -p "$profile" image build -t "pine-$image:dev" -f "src/Pine.$svc/Dockerfile" .
done
fi
pine_kubectl apply -f k8s/namespace.yaml
pine_kubectl -n pine create secret generic pine-secrets --from-env-file=.env --dry-run=client -o yaml | pine_kubectl apply -f -
pine_kubectl apply -f k8s/postgres.yaml -f k8s/media.yaml
pine_kubectl -n pine rollout status deployment/postgres --timeout=180s
pine_kubectl -n pine delete job pine-migrate --ignore-not-found
pine_kubectl apply -f k8s/migrate.yaml
pine_kubectl -n pine wait --for=condition=complete job/pine-migrate --timeout=180s
pine_kubectl apply -f k8s/webapi.yaml -f k8s/worker.yaml -f k8s/realtime.yaml
for svc in webapi worker realtime; do pine_kubectl -n pine rollout status "deployment/$svc" --timeout=180s; done
