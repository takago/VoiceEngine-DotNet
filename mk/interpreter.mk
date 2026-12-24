INTERPRETER_ANDROID := apps/VEApp.KonnyakuTalk/VEApp.KonnyakuTalk.csproj
INTERPRETER_ID := jp.takago.voiceengine.interpreter
INTERPRETER_APK := apps/VEApp.KonnyakuTalk/bin/Debug/net10.0-android/$(INTERPRETER_ID)-Signed.apk
.PHONY: interpreter-apk install-interpreter-apk interpreter-settings interpreter-tts-settings interpreter-test interpreter-log
interpreter-apk: sdk-check
	@test -d "$(ANDROID_SDK)" && test -d "$(JAVA_SDK)" || { echo 'Android SDK/JDK not found' >&2; exit 1; }
	"$(DOTNET)" build "$(INTERPRETER_ANDROID)" -c Debug -p:AndroidSdkDirectory="$(ANDROID_SDK)" -p:JavaSdkDirectory="$(JAVA_SDK)" -p:AndroidPackageFormats=apk -p:EmbedAssembliesIntoApk=true -p:AndroidEnableFastDeployment=false
	@test -f "$(INTERPRETER_APK)" && printf '%s\n' "$(INTERPRETER_APK)"
install-interpreter-apk:
	@test -f "$(INTERPRETER_APK)" || { echo 'Run make interpreter-apk first' >&2; exit 1; }
	"$(ADB)" install -r --no-incremental "$(INTERPRETER_APK)"
interpreter-settings:
	python3 tools/android_settings.py --adb "$(ADB)" --source "$(PRIVATE_SOURCE)/MotionAI-settings.json" --package "$(INTERPRETER_ID)"
interpreter-tts-settings:
	python3 tools/interpreter_tts_settings.py --adb "$(ADB)" --source "$(PRIVATE_SOURCE)/interpreter-tts.json"
interpreter-test: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project tests/InterpreterSmoke
interpreter-log:
	"$(ADB)" logcat -b crash -d -v threadtime

.PHONY: interpreter-fonts
interpreter-fonts:
	bash tools/prepare-interpreter-fonts.sh
interpreter-apk: interpreter-fonts

.PHONY: konnyaku-apk install-konnyaku-apk konnyaku-settings konnyaku-tts-settings konnyaku-test
konnyaku-apk: interpreter-apk
install-konnyaku-apk: install-interpreter-apk
konnyaku-settings: interpreter-settings
konnyaku-tts-settings: interpreter-tts-settings
konnyaku-test: interpreter-test
