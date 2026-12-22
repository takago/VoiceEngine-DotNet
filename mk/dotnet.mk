# User-local Microsoft SDK by default; explicit DOTNET_ROOT override is supported.
SHELL := /bin/bash
.SHELLFLAGS := -eu -o pipefail -c
.DEFAULT_GOAL := build
DOTNET_ROOT ?= $(HOME)/.dotnet
DOTNET := $(DOTNET_ROOT)/dotnet
CONFIGURATION ?= Release
export DOTNET_ROOT CONFIGURATION
export PATH := $(DOTNET_ROOT):$(DOTNET_ROOT)/tools:$(PATH)
.PHONY: sdk-check setup doctor
sdk-check:
	@test -x "$(DOTNET)" || { echo 'Microsoft .NET SDK not found. Run make setup.' >&2; exit 1; }
	@"$(DOTNET)" --version
setup:
	@if test -x "$(DOTNET)" && "$(DOTNET)" --version >/dev/null 2>&1; then echo 'Compatible SDK already installed.'; else \
	  tmp=$$(mktemp); trap 'rm -f "$$tmp"' EXIT; \
	  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$$tmp"; \
	  bash "$$tmp" --channel 10.0 --install-dir "$(DOTNET_ROOT)"; fi
	@"$(DOTNET)" --version
doctor: sdk-check
	@printf 'SDK executable: %s\n' "$(DOTNET)"
	@"$(DOTNET)" --info
