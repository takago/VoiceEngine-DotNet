TESTER := apps/VoiceEngine.Tester/VoiceEngine.Tester.csproj
CHAT_ANDROID := apps/VoiceEngine.Chat/VoiceEngine.Chat.csproj
BASIC_ANDROID := apps/VoiceEngine.BasicChat/VoiceEngine.BasicChat.csproj
CHAT_ID := jp.takago.voiceengine.chat.styled
BASIC_ID := jp.takago.voiceengine.chat
CHAT_APK := apps/VoiceEngine.Chat/bin/Debug/net10.0-android/$(CHAT_ID)-Signed.apk
BASIC_APK := apps/VoiceEngine.BasicChat/bin/Debug/net10.0-android/$(BASIC_ID)-Signed.apk
ADB = $(ANDROID_SDK)/platform-tools/adb
ANDROID_SDK ?= $(HOME)/Android/Sdk
JAVA_SDK ?= $(HOME)/Android/jdk
PRIVATE_SOURCE ?= $(HOME)/Downloads
.PHONY: prepare tester run devices test-tester test-chat-media tester-publish android-prepare apk install-apk chat
prepare: sdk-check
	python3 tools/import_private_settings.py --source "$(PRIVATE_SOURCE)"
	@python3 -c 'import ctypes; ctypes.CDLL("libportaudio.so.2")' 2>/dev/null || echo 'PortAudio not detected; Linux: sudo apt install libportaudio2 (Windows: provide portaudio.dll)'
tester: sdk-check
	"$(DOTNET)" build "$(TESTER)" -c "$(CONFIGURATION)"
run: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project "$(TESTER)"
devices: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project "$(TESTER)" -- --devices
test-tester: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project tests/TesterSmoke
test-chat-media: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project tests/ChatMediaSmoke
tester-publish: sdk-check
	"$(DOTNET)" publish "$(TESTER)" -c Release -o dist/tester
# Both applications use identical Android workload and native adapter.
.PHONY: basic-apk install-basic-apk android-settings basic-android-settings android-log basic-log android-audio-log
android-prepare: sdk-check
	@test -d "$(ANDROID_SDK)" && test -d "$(JAVA_SDK)" || { echo 'Set ANDROID_SDK and JAVA_SDK to your existing SDK/JDK paths' >&2; exit 1; }
	"$(DOTNET)" workload restore "$(CHAT_ANDROID)"
chat: apk
apk: sdk-check
	@test -d "$(ANDROID_SDK)" && test -d "$(JAVA_SDK)" || { echo 'Android SDK/JDK not found' >&2; exit 1; }
	"$(DOTNET)" build "$(CHAT_ANDROID)" -c Debug -p:AndroidSdkDirectory="$(ANDROID_SDK)" -p:JavaSdkDirectory="$(JAVA_SDK)" -p:AndroidPackageFormats=apk -p:EmbedAssembliesIntoApk=true -p:AndroidEnableFastDeployment=false
	@test -f "$(CHAT_APK)" && printf '%s\n' "$(CHAT_APK)"
basic-apk: sdk-check
	@test -d "$(ANDROID_SDK)" && test -d "$(JAVA_SDK)" || { echo 'Android SDK/JDK not found' >&2; exit 1; }
	"$(DOTNET)" build "$(BASIC_ANDROID)" -c Debug -p:AndroidSdkDirectory="$(ANDROID_SDK)" -p:JavaSdkDirectory="$(JAVA_SDK)" -p:AndroidPackageFormats=apk -p:EmbedAssembliesIntoApk=true -p:AndroidEnableFastDeployment=false
	@test -f "$(BASIC_APK)" && printf '%s\n' "$(BASIC_APK)"
install-apk:
	@test -f "$(CHAT_APK)" || { echo 'Run make apk first' >&2; exit 1; }
	"$(ADB)" install -r --no-incremental "$(CHAT_APK)"
install-basic-apk:
	@test -f "$(BASIC_APK)" || { echo 'Run make basic-apk first' >&2; exit 1; }
	"$(ADB)" install -r --no-incremental "$(BASIC_APK)"
android-settings:
	python3 tools/android_settings.py --adb "$(ADB)" --source "$(PRIVATE_SOURCE)/MotionAI-settings.json" --package "$(CHAT_ID)"
basic-android-settings:
	python3 tools/android_settings.py --adb "$(ADB)" --source "$(PRIVATE_SOURCE)/MotionAI-settings.json" --package "$(BASIC_ID)"
# No automatic log clearing: preserve evidence from a previous crash.
android-log basic-log:
	"$(ADB)" logcat -b crash -d -v threadtime
android-audio-log:
	"$(ADB)" logcat -s VoiceEngineAudio:I
