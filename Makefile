include mk/dotnet.mk
CORE := src/VoiceEngine.Core/VoiceEngine.Core.csproj
STEREO := adapters/StereoKit/VoiceEngine.StereoKit.csproj
TESTS := AecSmoke AudioParity RealtimeSmoke VoiceSmoke TesterSmoke ChatMediaSmoke ReplaySmoke InterpreterSmoke LanguagePracticeSmoke
.PHONY: build test test-aec test-audio-parity stereokit pack audit clean help
build: sdk-check
	"$(DOTNET)" build "$(CORE)" -c "$(CONFIGURATION)"
stereokit: sdk-check
	"$(DOTNET)" build "$(STEREO)" -c "$(CONFIGURATION)"
test: sdk-check
	@set -e; for t in $(TESTS); do "$(DOTNET)" run -c "$(CONFIGURATION)" --project "tests/$$t"; done
test-aec: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project tests/AecSmoke
test-audio-parity: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project tests/AudioParity
pack: sdk-check
	"$(DOTNET)" pack "$(CORE)" -c Release -o dist/nuget
	"$(DOTNET)" pack "$(STEREO)" -c Release -o dist/nuget
audit:
	python3 tools/audit.py
clean: sdk-check
	"$(DOTNET)" clean VoiceEngine-DotNet.slnx -c "$(CONFIGURATION)"
help:
	@echo 'make build | test | test-aec | test-audio-parity | stereokit | audit | pack | unity | unity-pack | unity-check | verify-dist | interpreter-apk | install-interpreter-apk | trainer-apk | install-trainer-apk | trainer-test'

.PHONY: unity unity-pack unity-check verify-dist
unity: sdk-check
	python3 tools/unity_package.py build
unity-pack: sdk-check
	python3 tools/unity_package.py pack
unity-check:
	python3 tools/unity_package.py check
verify-dist: sdk-check
	python3 tools/verify_distribution.py

include mk/tester.mk

include mk/interpreter.mk
include mk/practice.mk
