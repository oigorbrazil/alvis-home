using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AlvisHome;

// A card with a soft shadow, drawn under its own background: an effect would blur the text and redraw the whole card.
sealed class ShadedCard:Border
{
 const int Reach=14;const double Fall=4;
 static readonly Brush[] dark=Steps(.2),light=Steps(.05);
 internal bool Lifted{get;init;}=true;

 // Each ring adds a little; the closer to the card, the more, until the whole strength at its edge.
 static Brush[] Steps(double strength)
 {
  double all=Reach*(Reach+1)/2.0;var steps=new Brush[Reach];
  for(int i=0;i<Reach;i++){var brush=new SolidColorBrush(Colors.Black){Opacity=strength*(i+1)/all};brush.Freeze();steps[i]=brush;}
  return steps;
 }
 protected override void OnRender(DrawingContext ink)
 {
  if(Lifted&&ActualWidth>0&&ActualHeight>0){
   var steps=Theme.Dark?dark:light;
   for(int i=0;i<Reach;i++){double grow=Reach-i,round=CornerRadius.TopLeft+grow;ink.DrawRoundedRectangle(steps[i],null,new Rect(-grow,Fall-grow,ActualWidth+grow*2,ActualHeight+grow*2),round,round);}
  }
  base.OnRender(ink);
 }
}
