using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Text.RegularExpressions;
using Color = Avalonia.Media.Color;
using TextBlock = Avalonia.Controls.TextBlock;
using Border = Avalonia.Controls.Border;
using Grid = Avalonia.Controls.Grid;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Control = Avalonia.Controls.Control;
using StackPanel = Avalonia.Controls.StackPanel;
using FontWeight = Avalonia.Media.FontWeight;
using FontStyle = Avalonia.Media.FontStyle;
using TextWrapping = Avalonia.Media.TextWrapping;
using AInline = Avalonia.Controls.Documents.Inline;
using MInline = Markdig.Syntax.Inlines.Inline;

namespace VoiceEngine.Chat;

// Native Avalonia controls only. The parser produces an AST, never executable HTML.
internal static class MarkdownBubble
{
    internal static Func<Uri,Task<string>>? OpenAudio {get;set;}
    internal static Uri? ImageBase {get;set;}
    internal static bool SafeTypography {get;set;}=true;
    // Android family names vary by OS/vendor. Preserve the platform default first.
    static FontFamily BodyFont=>new FontFamily("sans-serif, Noto Sans CJK JP, Noto Sans JP, Noto Sans Symbols 2, Noto Color Emoji");
    static FontFamily CodeFont=>SafeTypography?BodyFont:new FontFamily("monospace, Noto Sans CJK JP, Noto Sans JP, Noto Color Emoji");
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UseEmphasisExtras().DisableHtml().Build();
    static SolidColorBrush Ink(string value)=>new(Color.Parse(value));
    static readonly SolidColorBrush Foreground=Ink("#EFF6F8"), Muted=Ink("#A6BBC6"), Accent=Ink("#83E0CE"),
        CodeInk=Ink("#F5CD88"), CodeBackground=Ink("#111B24"), Outline=Ink("#526775");
    static readonly Dictionary<string,SolidColorBrush> Colors=new(StringComparer.OrdinalIgnoreCase){
        ["red"]=Ink("#FFA5AC"),["green"]=Ink("#83E0AE"),["blue"]=Ink("#9DD1FF"),
        ["yellow"]=Ink("#F5CD88"),["purple"]=Ink("#D8B3FF"),["gray"]=Muted};
    internal static void ApplyPalette(string foreground,string muted,string accent,string code,string background,string outline,string red,string green,string blue,string yellow,string purple)
    {
        Foreground.Color=Color.Parse(foreground);Muted.Color=Color.Parse(muted);Accent.Color=Color.Parse(accent);
        CodeInk.Color=Color.Parse(code);CodeBackground.Color=Color.Parse(background);Outline.Color=Color.Parse(outline);
        Colors["red"].Color=Color.Parse(red);Colors["green"].Color=Color.Parse(green);Colors["blue"].Color=Color.Parse(blue);
        Colors["yellow"].Color=Color.Parse(yellow);Colors["purple"].Color=Color.Parse(purple);
    }
    static readonly Regex ColorText=new(@"\{(red|green|blue|yellow|purple|gray):([^{}\r\n]{1,256})\}",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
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

    internal static Control Render(string text,bool streaming=false)
    {
        try { var doc=Markdown.Parse(text,Pipeline);return Blocks(doc,text,0,streaming,InferBase(doc)??ImageBase); }
        catch(Exception) { return Plain(text); } // Unrecognized/malformed markup must not break chat.
    }
    // An unambiguous article link in the same message is a useful base; never guess across messages.
    static Uri? InferBase(ContainerBlock doc)
    {
        var candidates=new HashSet<Uri>();
        void Add(string? url){
            if(!Uri.TryCreate(url,UriKind.Absolute,out var u)||!MarkdownImage.Allowed(u)||IsAudio(u)||System.IO.Path.GetExtension(u.AbsolutePath).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".svg" or ".mp4" or ".webm")return;
            candidates.Add(new UriBuilder(u){Fragment=""}.Uri);
        }
        void WalkInline(MInline node,int depth){
            if(depth>24)return;
            if(node is LinkInline link){if(!link.IsImage)Add(link.Url);return;}
            if(node is AutolinkInline auto){Add(auto.Url);return;}
            if(node is ContainerInline c)foreach(var item in c)WalkInline(item,depth+1);
        }
        void WalkBlock(Block block,int depth){
            if(depth>12)return;
            if(block is LeafBlock leaf&&leaf.Inline is { } inline)WalkInline(inline,0);
            if(block is ContainerBlock c)foreach(var item in c)WalkBlock(item,depth+1);
        }
        WalkBlock(doc,0);return candidates.Count==1?candidates.First():null;
    }
    internal static TextBlock Plain(string text,double size=15,IBrush? foreground=null)
    {
        var block=new TextBlock{FontFamily=BodyFont,FontSize=size,Foreground=foreground??Foreground,TextWrapping=TextWrapping.Wrap};
        foreach(var run in EmojiInline.Runs(text,size))block.Inlines!.Add(run);
        return block;
    }
    static StackPanel Panel()=>new(){Spacing=7};
    static Border Frame(Control child,IBrush background)=>new(){Child=child,Background=background,Padding=new Thickness(8),CornerRadius=new CornerRadius(6)};
    static Control Blocks(ContainerBlock blocks,string source,int depth,bool streaming,Uri? mediaBase)
    {
        if(depth>12)return Plain(Original(blocks,source));
        var panel=Panel();foreach(var block in blocks)panel.Children.Add(BlockView(block,source,depth,streaming,mediaBase));return panel;
    }
    static string Original(MarkdownObject obj,string source)
    {
        int start=Math.Clamp(obj.Span.Start,0,source.Length),end=Math.Clamp(obj.Span.End+1,start,source.Length);
        return source.Substring(start,end-start);
    }
    static Control BlockView(Block block,string source,int depth,bool streaming,Uri? mediaBase)
    {
        switch(block){
            case HeadingBlock h: return InlineBlock(h,source,depth,streaming,mediaBase,Math.Max(16,23-h.Level),true);
            case ParagraphBlock p: return InlineBlock(p,source,depth,streaming,mediaBase);
            case FencedCodeBlock f: return Code(f.Lines.ToString(),f.Info??"");
            case CodeBlock c: return Code(c.Lines.ToString(),"");
            case QuoteBlock q:
                return new Border{Child=Blocks(q,source,depth+1,streaming,mediaBase),BorderBrush=Accent,BorderThickness=new Thickness(3,0,0,0),Padding=new Thickness(8,2,0,2)};
            case ListBlock list:
                var items=Panel();int n=int.TryParse(list.OrderedStart,out var first)?first:1;
                foreach(var item in list){
                    if(item is not ListItemBlock li)continue;
                    var row=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*")};
                    var marker=Plain(list.IsOrdered?$"{n++}.":"•",15,Accent);marker.Margin=new Thickness(0,0,8,0);row.Children.Add(marker);
                    var body=Blocks(li,source,depth+1,streaming,mediaBase);Grid.SetColumn(body,1);row.Children.Add(body);items.Children.Add(row);
                }return items;
            case Table table: return TableView(table,source,depth,streaming,mediaBase);
            case ThematicBreakBlock: return new Border{Height=1,Background=Outline,Margin=new Thickness(0,4)};
            case LinkReferenceDefinition: return new Border();
            case ContainerBlock container:return Blocks(container,source,depth+1,streaming,mediaBase);
            default:return Plain(Original(block,source));
        }
    }
    static Control Code(string text,string language)
    {
        var panel=Panel();if(!string.IsNullOrWhiteSpace(language))panel.Children.Add(Plain(language,11,Muted));
        var code=Plain(text,13,CodeInk);code.FontFamily=CodeFont;
        code.TextWrapping=TextWrapping.NoWrap;
        panel.Children.Add(new ScrollViewer{Content=code,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        return Frame(panel,CodeBackground);
    }
    static Control TableView(Table table,string source,int depth,bool streaming,Uri? mediaBase)
    {
        var rows=table.OfType<Markdig.Extensions.Tables.TableRow>().ToArray();int cols=rows.Length==0?0:rows.Max(r=>r.Count);
        if(cols==0||cols>20)return Plain(Original(table,source));
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions(string.Join(",",Enumerable.Repeat("*",cols))),MinWidth=100*cols};
        for(int r=0;r<rows.Length;r++){
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));int col=0;
            foreach(var cell in rows[r].OfType<TableCell>()){
                var view=new Border{Child=Blocks(cell,source,depth+1,streaming,mediaBase),BorderBrush=Outline,BorderThickness=new Thickness(.5),Padding=new Thickness(6),Background=rows[r].IsHeader?CodeBackground:null};
                Grid.SetRow(view,r);Grid.SetColumn(view,col++);grid.Children.Add(view);
            }
        }
        return new ScrollViewer{Content=grid,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
    static Control InlineBlock(LeafBlock leaf,string source,int depth,bool streaming,Uri? mediaBase,double size=15,bool heading=false)
    {
        var panel=Panel();var text=new TextBlock{FontFamily=BodyFont,FontSize=size,Foreground=heading?Accent:Foreground,FontWeight=heading&&!SafeTypography?FontWeight.SemiBold:FontWeight.Normal,TextWrapping=TextWrapping.Wrap};
        var extras=new List<Control>();
        if(leaf.Inline is { } inline)foreach(var child in inline)foreach(var item in Inlines(child,source,extras,depth+1,streaming,mediaBase,size))text.Inlines!.Add(item);
        if(text.Inlines!.Count>0)panel.Children.Add(text);
        foreach(var extra in extras)panel.Children.Add(extra);
        return panel;
    }
    static IEnumerable<AInline> Inlines(MInline node,string source,List<Control> extras,int depth,bool streaming,Uri? mediaBase,double size)
    {
        if(depth>24){foreach(var run in EmojiInline.Runs(Original(node,source),size))yield return run;yield break;}
        switch(node){
            case LiteralInline literal:
                string value=literal.Content.ToString();int offset=0;
                foreach(Match m in ColorText.Matches(value)){
                    if(m.Index>offset)foreach(var run in EmojiInline.Runs(value.Substring(offset,m.Index-offset),size))yield return run;
                    foreach(var run in EmojiInline.Runs(m.Groups[2].Value,size,Colors[m.Groups[1].Value]))yield return run;offset=m.Index+m.Length;
                }
                if(offset<value.Length)foreach(var run in EmojiInline.Runs(value.Substring(offset),size))yield return run;yield break;
            case CodeInline code:foreach(var run in EmojiInline.Runs(code.Content,size,CodeInk,CodeFont))yield return run;yield break;
            case LineBreakInline:yield return new LineBreak();yield break;
            case HtmlEntityInline entity:foreach(var run in EmojiInline.Runs(entity.Transcoded.ToString(),size))yield return run;yield break;
            case EmphasisInline emphasis:
                var span=new Span();
                if(emphasis.DelimiterChar=='~')span.TextDecorations=TextDecorations.Strikethrough;
                else if(emphasis.DelimiterCount>=2){if(SafeTypography)span.Foreground=Accent;else span.FontWeight=FontWeight.Bold;}
                else {if(SafeTypography)span.Foreground=Muted;else span.FontStyle=FontStyle.Italic;}
                foreach(var child in emphasis)foreach(var part in Inlines(child,source,extras,depth+1,streaming,mediaBase,size))span.Inlines.Add(part);
                yield return span;yield break;
            case LinkInline link:
                var url=link.Url;var uri=MarkdownImage.Resolve(url,mediaBase);
                string label=string.Concat(link.Select(InlineText));if(string.IsNullOrWhiteSpace(label))label=url??"リンク";
                // Do not create interactive network controls until the response is complete.
                if(streaming){foreach(var run in EmojiInline.Runs(label,size,Accent))yield return run;yield break;}
                if(link.IsImage){
                    var imageUri=MarkdownImage.Resolve(url,mediaBase);
                    extras.Add(imageUri==null?Plain("画像URLを解決できないか未許可（相対URLの場合は基準URLを確認）："+label+" / "+(url??"（URLなし）"),13,Muted):new MarkdownImage(imageUri,label));yield break;}

                if(uri==null){foreach(var run in EmojiInline.Runs(label+"（リンク無効）",size))yield return run;yield break;}
                if(IsAudio(uri)){extras.Add(AudioLink(label,uri));yield break;}
                yield return Link(label,uri);yield break;
            case AutolinkInline auto:
                var u=MarkdownImage.Resolve(auto.Url,mediaBase);
                if(streaming||u==null){foreach(var run in EmojiInline.Runs(auto.Url,size))yield return run;yield break;}
                if(IsAudio(u)){extras.Add(AudioLink(auto.Url,u));yield break;}
                yield return Link(auto.Url,u);yield break;
            case ContainerInline container:
                foreach(var child in container)foreach(var part in Inlines(child,source,extras,depth+1,streaming,mediaBase,size))yield return part;yield break;
            default:foreach(var run in EmojiInline.Runs(Original(node,source),size))yield return run;yield break;
        }
    }
    static bool IsAudio(Uri uri)=>System.IO.Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is
        ".ogg" or ".oga" or ".opus" or ".mp3" or ".wav" or ".flac" or ".m4a" or ".aac" or ".weba" or ".mid" or ".midi";
    static Control AudioLink(string label,Uri uri)
    {
        var panel=Panel();panel.Children.Add(Plain(label,14,Accent));
        var status=Plain("外部プレーヤーで開きます．会話中は切断します．",12,Muted);
        var play=new Avalonia.Controls.Button{Content="音声・音楽を開く",HorizontalAlignment=HorizontalAlignment.Left};
        play.Click+=async(_,_)=>{
            if(OpenAudio==null)return;
            play.IsEnabled=false;
            try{status.Text=await OpenAudio(uri);}finally{play.IsEnabled=true;}
        };
        panel.Children.Add(play);panel.Children.Add(status);return Frame(panel,CodeBackground);
    }
    static AInline Link(string label,Uri uri)=>new InlineUIContainer{Child=new HyperlinkButton{Content=Plain(label,14,Accent),NavigateUri=uri,Padding=new Thickness(0),MaxWidth=240}};
    static string InlineText(MInline node)=>node switch{
        LiteralInline l=>l.Content.ToString(),CodeInline c=>c.Content,HtmlEntityInline h=>h.Transcoded.ToString(),LineBreakInline=>" ",
        ContainerInline c=>string.Concat(c.Select(InlineText)),_=>""};
}
