namespace NightreignCompanion.Core;

/// <summary>A standalone timing ruler. No game events, prediction or production cue profile.</summary>
public sealed class FramePractice
{
    public const int Attempts=8;
    public int Fps { get; }
    public int Interval { get; }
    public int Lead { get; }
    private readonly double?[] _errors=new double?[Attempts];
    private double _position;
    private double Grace=>Fps*.32;
    public int Beat=>Math.Clamp((int)Math.Floor((_position-Grace)/Interval)+1,1,Attempts);
    public bool Done=>_position>=Attempts*Interval+Grace;
    public double Remaining=>Done ? 0 : Beat*Interval-_position;
    public double Fraction=>Math.Clamp((Interval-Grace-Remaining)/(Interval-Grace),0,1);
    public bool Prompt=>!Done && Remaining>=0 && Remaining<=Lead+1e-5;
    public double? Offset(int beat)=>_errors[beat-1];
    public int Recorded=>_errors.Count(x=>x.HasValue);
    public double? MeanAbsoluteFrames=>Recorded==0 ? null : _errors.Where(x=>x.HasValue).Average(x=>Math.Abs(x!.Value));

    public FramePractice(int fps,int interval,int lead)
    {
        if(fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        if(interval<fps || interval>fps*5) throw new ArgumentOutOfRangeException(nameof(interval));
        if(lead<0 || lead>fps*.5) throw new ArgumentOutOfRangeException(nameof(lead));
        Fps=fps;Interval=interval;Lead=lead;
    }
    public void Advance(TimeSpan elapsed)
    {
        var next=elapsed.TotalSeconds*Fps;
        if(next<_position) throw new ArgumentOutOfRangeException(nameof(elapsed));
        _position=next;
    }
    public bool Record(TimeSpan elapsed)
    {
        Advance(elapsed);
        if(Done || Offset(Beat).HasValue || Remaining>Fps*.6) return false;
        _errors[Beat-1]=-Remaining;
        return true;
    }
}
