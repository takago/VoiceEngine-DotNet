namespace VoiceEngine.ConversationShared;

internal enum HistoryMode { Merged, Chat, Individual }

// Store individual turns permanently (within the bounded local history).
// Merging is only a projection of completed speaker runs, never destructive.
internal sealed class ConversationHistory
{
    // Three-column grid: full width, other speaker left, or own speaker right.
    public static (int Column,int Span) HistoryPlacement(bool chat,bool translated)=>chat?(translated?0:1,2):(0,3);
    internal sealed record Card(long Id, long Run, string SourceLanguage,
        IReadOnlyList<TranslationProtocol.Translation> Turns, IReadOnlyList<long> TurnIds)
    {
        public string[] Texts(bool translated)=>Turns.Select(t=>translated?t.Text:t.SourceText).ToArray();
        public string Language(bool translated)=>translated?Turns[0].TargetLanguage:SourceLanguage;
    }
    readonly List<Card> turns=new();
    readonly int maxTurns;
    long nextId, run;
    string? activeLanguage;
    IReadOnlyList<Card>? merged;
    public ConversationHistory(int maxTurns=24)=>this.maxTurns=maxTurns>0?maxTurns:throw new ArgumentOutOfRangeException(nameof(maxTurns));
    public static HistoryMode NextMode(HistoryMode mode)=>mode switch {HistoryMode.Merged=>HistoryMode.Chat,HistoryMode.Chat=>HistoryMode.Individual,_=>HistoryMode.Merged};
    public static HistoryMode RestoreMode(HistoryMode? mode,bool legacyChat)=>mode is HistoryMode.Merged or HistoryMode.Chat or HistoryMode.Individual?mode.Value:legacyChat?HistoryMode.Chat:HistoryMode.Merged;
    public IReadOnlyList<Card> Cards=>GetCards(HistoryMode.Merged);
    public IReadOnlyList<Card> GetCards(HistoryMode mode)
    {
        if(mode==HistoryMode.Individual)return turns;
        if(merged!=null)return merged;
        var result=new List<Card>();
        foreach(var group in turns.GroupBy(t=>t.Run)){
            var items=group.ToArray();var first=items[0];
            if(items.Length==1||(activeLanguage!=null&&first.Run==run))result.AddRange(items);
            else result.Add(first with {Turns=items.SelectMany(t=>t.Turns).ToArray(),TurnIds=items.Select(t=>t.Id).ToArray()});
        }
        return merged=result;
    }
    public void Append(TranslationProtocol.Translation turn)=>AppendTracked(turn);
    public long AppendTracked(TranslationProtocol.Translation turn)
    {
        var speaker=turn.SourceLanguage+":"+(turn.IsLearner?.ToString()??"interpreter");
        if(activeLanguage!=speaker){FinishRun();activeLanguage=speaker;run++;}
        var id=++nextId;turns.Add(new Card(id,run,turn.SourceLanguage,new[]{turn},new[]{id}));
        if(turns.Count>maxTurns)turns.RemoveRange(0,turns.Count-maxTurns);
        merged=null;return id;
    }
    // Enrichment does not change identity, order or speaker runs. Deleted turns stay deleted.
    public bool Enrich(long id,string? translation=null,string? feedback=null)
    {
        var index=turns.FindIndex(t=>t.Id==id);if(index<0)return false;
        var card=turns[index];var old=card.Turns[0];
        turns[index]=card with {Turns=new[]{old with {Text=translation??old.Text,Feedback=feedback??old.Feedback}}};
        merged=null;return true;
    }
    public void FinishRun(){activeLanguage=null;merged=null;}
    public bool Remove(Card card){var ids=card.TurnIds.ToHashSet();var changed=turns.RemoveAll(t=>ids.Contains(t.Id))>0;if(changed)merged=null;return changed;}
    public void Clear(){turns.Clear();activeLanguage=null;merged=null;}
}
