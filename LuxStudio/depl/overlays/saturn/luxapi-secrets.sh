kubectl create secret generic luxapi-secrets \
  --from-literal=smtp-user='<your-smtp-username>' \
  --from-literal=smtp-password='<your-smtp-password>' \
  --namespace=luxstudio-saturn

kubectl create secret generic rabbitmq-secret \
  --from-literal=RABBITMQ_DEFAULT_USER='<rabbitmq-user>' \
  --from-literal=RABBITMQ_DEFAULT_PASS='<rabbitmq-password>' \
  --namespace=luxstudio-saturn
