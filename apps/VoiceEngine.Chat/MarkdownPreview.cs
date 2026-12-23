namespace VoiceEngine.Chat;

internal sealed partial class MarkdownBubble
{
    internal const string Preview="""
        ## Markdown 表示テスト
        **太字**，*斜体*，~~取り消し線~~，`inline code 日本語`．
        通常：日本語，漢字，仮名，ABC 123 → ± × Ω μ ✓ ★．
        **強調：日本語，漢字，仮名，ABC 123 → ± × Ω μ ✓ ★．**
        絵文字：😀 😂 🎵 🌏 🔍 🚀 🎉 ❤️ 👍🏽 👩‍💻 🇯🇵 1️⃣．
        **強調中の絵文字：😊 🎶**，*斜体中の絵文字：🌸*，{blue:色指定：😎}．
        {red:赤色} {green:緑色} {blue:青色} {yellow:黄色} {purple:紫色}

        - 箇条書き
          - 入れ子の項目
        - 日本語の折り返し

        1. 最初の項目
        2. 次の項目

        > 引用文です．

        | 信号 | 説明 |
        | --- | --- |
        | MIC | マイク入力 |
        | REF | 再生参照 |

        ```csharp
        Console.WriteLine("Hello, VoiceEngine!");
        ```

        [Avalonia](https://avaloniaui.net/)

        [音声リンク表示テスト（再生先は例示）](https://example.invalid/test.ogg)

        ![PNG画像テスト](https://httpbin.org/image/png)

        ---
        HTMLは実行されません． <script>alert(1)</script>
        """;
}
