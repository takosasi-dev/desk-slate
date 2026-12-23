# 配る APK の R8 の決まり。使っていない物を落とし、最適化だけする。
# 名前は変えない: 落ちた時の記録をそのまま読めるように(ソースは公開しているので、隠す意味も無い)。
-dontobfuscate
-keepattributes SourceFile,LineNumberTable
