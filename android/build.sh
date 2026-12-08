#!/bin/bash
# 考场时钟 Android 版 打包脚本（Linux / macOS / Windows 的 WSL）
# 不依赖 Gradle 和 Android Studio，只需要这些命令行工具：
#   Ubuntu/Debian 安装： sudo apt install default-jdk-headless aapt apksigner zipalign dalvik-exchange libandroid-23-java
# 输出：dist/ExamClock-Android.apk
set -euo pipefail
cd "$(dirname "$0")"

ANDROID_JAR=${ANDROID_JAR:-/usr/lib/android-sdk/platforms/android-23/android.jar}
DX_JAR=${DX_JAR:-/usr/share/java/com.android.dx.jar}
SRC=app/src/main
BUILD=${BUILD_DIR:-build}
OUT=../dist/ExamClock-Android.apk
KEYSTORE=debug.keystore   # 自签名密钥（口令 android）。升级安装时必须用同一个密钥，所以请保留这个文件

for f in "$ANDROID_JAR" "$DX_JAR"; do [ -f "$f" ] || { echo "[错误] 找不到 $f，请先安装依赖（见脚本开头）"; exit 1; }; done
for c in aapt javac zipalign apksigner keytool; do command -v $c >/dev/null || { echo "[错误] 找不到命令 $c，请先安装依赖（见脚本开头）"; exit 1; }; done

rm -rf "$BUILD"; mkdir -p "$BUILD"/{gen,classes} ../dist

echo "1/6 编译资源（图标、样式、清单）"
aapt package -f -m -J "$BUILD/gen" -M $SRC/AndroidManifest.xml -S $SRC/res -I "$ANDROID_JAR" \
  --min-sdk-version 23 --target-sdk-version 30 --version-code 1 --version-name 1.0.0 -F "$BUILD/resources.ap_"

echo "2/6 编译 Java"
# --release 8：生成 Java 8 字节码（dx 不支持 lambda，代码里没有使用）
javac -encoding UTF-8 --release 8 -Xlint:-options -cp "$ANDROID_JAR" -d "$BUILD/classes" \
  $(find $SRC/java "$BUILD/gen" -name '*.java')

echo "3/6 转换为 Android 的 dex 格式"
java -cp "$DX_JAR" com.android.dx.command.Main --dex --min-sdk-version=23 --output="$BUILD/classes.dex" "$BUILD/classes"

echo "4/6 打包"
cp "$BUILD/resources.ap_" "$BUILD/unsigned.apk"
( cd "$BUILD" && aapt add -f unsigned.apk classes.dex >/dev/null )

echo "5/6 对齐"
zipalign -f -p 4 "$BUILD/unsigned.apk" "$BUILD/aligned.apk"

echo "6/6 签名"
if [ ! -f "$KEYSTORE" ]; then
  keytool -genkeypair -keystore "$KEYSTORE" -storepass android -keypass android -alias examclock \
    -keyalg RSA -keysize 2048 -validity 36500 -dname "CN=ExamClock" >/dev/null 2>&1
fi
apksigner sign --ks "$KEYSTORE" --ks-pass pass:android --key-pass pass:android --ks-key-alias examclock --out "$OUT" "$BUILD/aligned.apk"
rm -f "$OUT.idsig"   # apksigner 附带生成的辅助文件，不需要
apksigner verify --verbose "$OUT" | head -3
echo "完成：$(cd .. && pwd)/dist/ExamClock-Android.apk（$(du -h "$OUT" | cut -f1)）"
