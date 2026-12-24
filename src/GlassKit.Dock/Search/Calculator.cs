using System.Globalization;

namespace GlassKit.Dock.Search;

// Bounded grammar. No scripting host, variable lookup or external calls.
sealed class Calculator(string text)
{
    int pos,depth;
    bool Eat(char token){
        while(pos<text.Length&&char.IsWhiteSpace(text[pos]))pos++;
        if(pos==text.Length||text[pos]!=token)return false;
        pos++;return true;
    }
    double Expression(int priority=0){
        if(++depth>32)throw new FormatException();
        double v;
        if(Eat('-'))v=-Expression(3);
        else if(Eat('+'))v=Expression(3);
        else{
            bool root=text.AsSpan(pos).StartsWith("sqrt",StringComparison.OrdinalIgnoreCase);
            if(root)pos+=4;
            if(Eat('(')){
                v=Expression();
                if(!Eat(')'))throw new FormatException();
                if(root)v=Math.Sqrt(v);
            }else{
                if(root)throw new FormatException();
                int start=pos;
                while(pos<text.Length&&(char.IsAsciiDigit(text[pos])||text[pos] is '.' or ','))pos++;
                v=double.Parse(text[start..pos].Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture);
            }
        }
        while(true){
            if(priority<=1&&Eat('+'))v+=Expression(2);
            else if(priority<=1&&Eat('-'))v-=Expression(2);
            else if(priority<=2&&Eat('*'))v*=Expression(3);
            else if(priority<=2&&Eat('/'))v/=Expression(3);
            else if(priority<=3&&Eat('^'))v=Math.Pow(v,Expression(3));
            else break;
        }
        depth--;return v;
    }
    public static Hit? Evaluate(string query){
        if(query.Length>200||query.IndexOfAny(['+','-','*','/','^','('])<0)return null;
        try{
            var parser=new Calculator(query);
            var result=parser.Expression();
            if(parser.pos!=query.Length||!double.IsFinite(result))return null;
            var value=result.ToString("G14",CultureInfo.CurrentCulture);
            return new("math",value,query+"   ·   Скопировать результат",value,"\uE8EF");
        }catch(FormatException){return null;}
    }
}
