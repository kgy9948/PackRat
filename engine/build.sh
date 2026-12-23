#!/bin/bash
# Android 용 클라우드 엔진(rclone) 만들기 → ../android/app/src/main/jniLibs/<abi>/librclone.so  (git 에는 넣지 않음)
#   bash engine/build.sh [arm64-v8a] [x86_64]     필요: GOROOT (Go 1.26+), ANDROID_NDK
# 공식 시험판 대신 직접 만드는 까닭: 16KB 페이지 기기에서도 실행되도록 정렬 · 쓰는 명령만 넣어 크기를 줄임. 소스는 go.sum 으로 고정된 공식 태그
set -e
cd "$(dirname "$0")"
: "${GOROOT:=G:/as/go/go1.26.12}"; : "${ANDROID_NDK:=$LOCALAPPDATA/Android/Sdk/ndk/27.3.13750724}"
export GOROOT GOPATH="${GOPATH:-G:/as/go/path}" GOCACHE="${GOCACHE:-G:/as/go/cache}" GOTOOLCHAIN=local GOFLAGS=-mod=mod
export GOOS=android CGO_ENABLED=1
BIN=$(ls -d "$(cygpath -m "$ANDROID_NDK" 2>/dev/null || echo "$ANDROID_NDK")"/toolchains/llvm/prebuilt/*/bin); EXT=; [ -f "$BIN/aarch64-linux-android26-clang.cmd" ] && EXT=.cmd
for abi in ${@:-arm64-v8a x86_64}; do
  case $abi in arm64-v8a) export GOARCH=arm64 CC="$BIN/aarch64-linux-android26-clang$EXT";; x86_64) export GOARCH=amd64 CC="$BIN/x86_64-linux-android26-clang$EXT";; *) echo "abi? $abi"; exit 1;; esac
  out=../android/app/src/main/jniLibs/$abi/librclone.so; mkdir -p "$(dirname "$out")"
  "$GOROOT/bin/go" build -p 4 -trimpath -buildvcs=false -ldflags "-s -w -X github.com/rclone/rclone/fs.VersionSuffix= -extldflags=-Wl,-z,max-page-size=16384" -o "$out" .
  ls -l "$out"
done
