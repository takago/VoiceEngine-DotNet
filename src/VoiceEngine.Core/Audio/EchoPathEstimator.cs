using System;
using System.Numerics;

namespace VoiceEngine.Core.Audio;

internal static class EchoPathEstimator
{
    const int Rate=AcousticEchoCanceller.SampleRate;
    // Offline GCC-PHAT. Signed lag diagnoses reference clock errors; not used to change the live AEC filter.
    public static (int lag,double corr,double phat) Estimate(float[] m,float[] r,int start,int length){int n=1;while(n<2*length)n*=2;var a=new Complex[n];var b=new Complex[n];for(int i=0;i<length;i++){double w=.5-.5*Math.Cos(2*Math.PI*i/(length-1));a[i]=m[start+i]*w;b[i]=r[start+i]*w;}Fft(a,false);Fft(b,false);for(int i=0;i<n;i++){var z=a[i]*Complex.Conjugate(b[i]);a[i]=z.Magnitude>1e-10?z/z.Magnitude:Complex.Zero;}Fft(a,true);int lag=0;double best=0;int max=Math.Min(Rate/2,length/2);for(int l=-max;l<=max;l++){double v=Math.Abs(a[(l+n)%n].Real);if(v>best){best=v;lag=l;}}double xy=0,xx=0,yy=0;for(int i=Math.Max(0,lag);i<Math.Min(length,length+lag);i++){double x=m[start+i],y=r[start+i-lag];xy+=x*y;xx+=x*x;yy+=y*y;}return(lag,Math.Abs(xy)/Math.Sqrt(Math.Max(1e-20,xx*yy)),best);}
    // A PHAT peak locates the impulse response, not necessarily the peak of
    // the raw waveform correlation. Check the neighborhood without moving the PHAT lag.
    internal static double SetupLocalCorrelation(float[] m,float[] r,int start,int length,int lag){
        double best=0;
        for(int l=lag-32;l<=lag+32;l++){
            int from=Math.Max(0,l),to=Math.Min(length,length+l);double sx=0,sy=0,xx=0,yy=0,xy=0;int count=0;
            for(int i=from;i<to;i+=2){double x=m[start+i],y=r[start+i-l];sx+=x;sy+=y;xx+=x*x;yy+=y*y;xy+=x*y;count++;}
            if(count<1)continue;xx-=sx*sx/count;yy-=sy*sy/count;xy-=sx*sy/count;
            if(xx>1e-12&&yy>1e-12)best=Math.Max(best,Math.Min(1,Math.Abs(xy)/Math.Sqrt(xx*yy)));
        }return best;
    }
    // Regularized Welch cross-spectrum estimate: H=Sxy/(Sxx+lambda).
    // Align the reference first, retain only the causal FIR span and reverse
    // coefficients for AcousticEchoCanceller.Dot (oldest reference sample first).
    internal static float[] FitSetupWeights(float[] mic,float[] reference,int count,int delay,int taps,System.Threading.CancellationToken ct){
        const int n=8192,hop=n/2;var a=new Complex[n];var b=new Complex[n];var cross=new Complex[n];var power=new double[n];var window=new double[n];
        for(int i=0;i<n;i++)window[i]=.5-.5*Math.Cos(2*Math.PI*i/(n-1));
        int blocks=0;for(int start=delay;start+n<=count;start+=hop){ct.ThrowIfCancellationRequested();
            for(int i=0;i<n;i++){a[i]=reference[start+i-delay]*window[i];b[i]=mic[start+i]*window[i];}
            Fft(a,false);Fft(b,false);for(int i=0;i<n;i++){power[i]+=a[i].Real*a[i].Real+a[i].Imaginary*a[i].Imaginary;cross[i]+=Complex.Conjugate(a[i])*b[i];}blocks++;
        }
        double peak=0;for(int i=0;i<n;i++)peak=Math.Max(peak,power[i]);
        if(blocks<4||peak<1e-8)throw new InvalidOperationException("エコー学習に必要な試験音声が不足しています．");
        double lambda=peak*1e-4;for(int i=0;i<n;i++)a[i]=cross[i]/(power[i]+lambda);Fft(a,true);
        var weights=new float[taps];for(int i=0;i<taps;i++)weights[taps-1-i]=(float)a[i].Real;
        return weights;
    }
    internal static void Fft(Complex[] a,bool inverse){int n=a.Length;for(int i=1,j=0;i<n;i++){int bit=n>>1;for(; (j&bit)!=0;bit>>=1)j^=bit;j^=bit;if(i<j){var t=a[i];a[i]=a[j];a[j]=t;}}for(int len=2;len<=n;len*=2){double ang=(inverse?2:-2)*Math.PI/len;var step=new Complex(Math.Cos(ang),Math.Sin(ang));for(int i=0;i<n;i+=len){var w=Complex.One;for(int j=0;j<len/2;j++){var u=a[i+j];var v=a[i+j+len/2]*w;a[i+j]=u+v;a[i+j+len/2]=u-v;w*=step;}}}if(inverse)for(int i=0;i<n;i++)a[i]/=n;}
}
