# Notification

# Restoring Packages
The `zuhid_artifacts` Azure Artifacts feed requires authentication. Install the Azure Artifacts Credential Provider once, then restore interactively and sign in with the device-code link it prints:
```sh
sh -c "$(curl -fsSL https://aka.ms/install-artifacts-credprovider.sh)" # install credential provider
dotnet restore --interactive # sign in when prompted; the token is cached
```

# Git Commands
```sh
git checkout main && git merge --squash dev # squash commit
git commit -m "Your custom commit message" # commit message
```
