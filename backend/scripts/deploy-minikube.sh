#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
profile=${PINE_MINIKUBE_PROFILE:-pine}
namespace=${PINE_NAMESPACE:-pine}
env_file=${PINE_ENV_FILE:-.env}
test -r "$env_file" || { echo "Run make init or provide PINE_ENV_FILE" >&2; exit 1; }

kube() { minikube -p "$profile" kubectl -- --context "$profile" "$@"; }
pine() { kube -n "$namespace" "$@"; }

minikube -p "$profile" status >/dev/null
kube create namespace "$namespace" --dry-run=client -o yaml | kube apply -f -
pine create secret generic pine-secrets --from-env-file="$env_file" --dry-run=client -o yaml | pine apply -f -
pine create configmap pine-observability \
  --from-file=prometheus.yml=observability/prometheus.yaml \
  --from-file=enabled_plugins=observability/rabbitmq-plugins \
  --dry-run=client -o yaml | pine apply -f -
pine apply -f k8s/platform.yaml
for app in postgres rabbitmq; do pine rollout status "deployment/$app" --timeout=300s; done
for app in webapi worker realtime; do minikube -p "$profile" image load --overwrite "pine-$app:dev"; done
migration=$(pine create -f k8s/migrate.yaml -o name)
if ! pine wait --for=condition=complete "$migration" --timeout=180s; then
  pine logs "$migration" >&2
  exit 1
fi
pine apply -f k8s/apps.yaml
for app in accounts catalog conversations notifications worker realtime webapi; do
  pine rollout restart "deployment/$app"
done
for app in accounts catalog conversations notifications worker realtime webapi; do
  pine rollout status "deployment/$app" --timeout=240s
done
