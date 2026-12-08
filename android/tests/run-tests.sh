#!/bin/bash
# 在电脑上运行 Android 版的核心逻辑测试（不需要手机）。需要 JDK 和 Node.js(+playwright，用于生成对照答案)。
set -e
cd "$(dirname "$0")/.."
OUT=${TMPDIR:-/tmp}/examclock-android-test; rm -rf "$OUT"; mkdir -p "$OUT/classes"
SRC=app/src/main/java/com/examclock
javac -encoding UTF-8 -cp tests/jvm/lib/json.jar -d "$OUT/classes" \
  $SRC/{ExamSession,ExamRules,Settings,Snapshot,ExamLogic,Fmt,TextMeasurer,ClockLayout}.java tests/jvm/{Render,LayoutTests,LogicTest}.java
node tests/jvm/expected-gen.js "$OUT/expected.json"
java -Dfile.encoding=UTF-8 -Dstdout.encoding=UTF-8 -Djava.awt.headless=true -Dexpected="$OUT/expected.json" -cp "$OUT/classes:tests/jvm/lib/json.jar" LogicTest
