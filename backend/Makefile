.PHONY: init up down check migrate
init:
	sh scripts/init-env.sh
up:
	docker compose up --build -d
down:
	docker compose down
check:
	sh scripts/check.sh
migrate:
	dotnet run --project src/Pine.WebApi -- --migrate

.PHONY: minikube-deploy
minikube-deploy:
	docker compose build webapi worker realtime
	sh scripts/deploy-minikube.sh
