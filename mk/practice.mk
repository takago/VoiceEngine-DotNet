PRACTICE_ANDROID := apps/VoiceEngine.LanguagePractice/VoiceEngine.LanguagePractice.csproj
PRACTICE_ID := jp.takago.voiceengine.languagepractice
PRACTICE_APK := apps/VoiceEngine.LanguagePractice/bin/Debug/net10.0-android/$(PRACTICE_ID)-Signed.apk
.PHONY: practice-fonts practice-apk install-practice-apk practice-settings practice-tts-settings practice-test practice-log
practice-fonts: interpreter-fonts
	mkdir -p apps/VoiceEngine.LanguagePractice/Assets/Fonts
	cp apps/KonnyakuTalk/Assets/Fonts/{NotoSansCJKjp-Regular.otf,NotoSansCJKjp-Bold.otf,LICENSE.txt} apps/VoiceEngine.LanguagePractice/Assets/Fonts/
practice-apk: sdk-check practice-fonts
	@test -d "$(ANDROID_SDK)" && test -d "$(JAVA_SDK)" || { echo 'Android SDK/JDK not found' >&2; exit 1; }
	"$(DOTNET)" build "$(PRACTICE_ANDROID)" -c Debug -p:AndroidSdkDirectory="$(ANDROID_SDK)" -p:JavaSdkDirectory="$(JAVA_SDK)" -p:AndroidPackageFormats=apk -p:EmbedAssembliesIntoApk=true -p:AndroidEnableFastDeployment=false
	@test -f "$(PRACTICE_APK)" && printf '%s\n' "$(PRACTICE_APK)"
install-practice-apk:
	@test -f "$(PRACTICE_APK)" || { echo 'Run make practice-apk first' >&2; exit 1; }
	"$(ADB)" install -r --no-incremental "$(PRACTICE_APK)"
practice-settings:
	python3 tools/android_settings.py --adb "$(ADB)" --source "$(PRIVATE_SOURCE)/MotionAI-settings.json" --package "$(PRACTICE_ID)"
practice-tts-settings:
	python3 tools/interpreter_tts_settings.py --adb "$(ADB)" --source "$(PRIVATE_SOURCE)/interpreter-tts.json" --package "$(PRACTICE_ID)"
practice-test: sdk-check
	"$(DOTNET)" run -c "$(CONFIGURATION)" --project tests/LanguagePracticeSmoke
practice-log:
	"$(ADB)" logcat -b crash -d -v threadtime

# Public application name; keep existing paths/targets and Android ID compatible.
.PHONY: trainer-apk install-trainer-apk trainer-settings trainer-tts-settings trainer-test trainer-log
trainer-apk: practice-apk
install-trainer-apk: install-practice-apk
trainer-settings: practice-settings
trainer-tts-settings: practice-tts-settings
trainer-test: practice-test
trainer-log: practice-log
