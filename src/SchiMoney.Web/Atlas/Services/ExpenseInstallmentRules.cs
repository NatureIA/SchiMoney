using System.Globalization;
using System.Text.RegularExpressions;

namespace Atlas.Services;

// Payment method sets the existing posting-date convention; quantity sets the schedule.
// Retain legacy one-installment credit/boleto groups for compatibility.
public static class ExpenseInstallmentRules {
    public static bool IsInstallment(bool recurring,string method,int quantity) =>
        !recurring && (quantity>1 || method is "Crédito" or "Boleto");
    public static bool CanMarkFirstPaid(string method) => method is "Pix" or "Dinheiro" or "Débito" or "Transferência";
    public static bool IsPaidAtCreation(string method,bool firstPaid,int index) =>
        index==0 && CanMarkFirstPaid(method) && firstPaid;

    // 1 = no stated installment; 0 = explicitly split, count unspecified;
    // -1 = invalid count. Only recognize a quantity attached to payment/schedule words.
    public static int DetectQuantity(string text) {
        var s=AtlasMacroParser.Normalize(text);
        if(Regex.IsMatch(s,@"\b(?:sem parcelamento|sem parcelas|nao parcelei|nao parcelad[oa]|nao vou parcelar|nao foi parcelad[oa])\b"))
            return 1;
        const string quantity=@"(?<n>\d+|um|uma|dois|duas|tres|quatro|cinco|seis|sete|oito|nove|dez)";
        var count=Regex.Match(s,@"(?<![\d.,])\b"+quantity+@"\s*(?:x|vez|vezes|parcelas?|prestacoes)\b");
        if(!count.Success)
            count=Regex.Match(s,@"\b(?:em|fazer|farei|fac[o]|dividi em|dividid[oa] em)\s+"+quantity+@"\s*(?:pix|pagamentos)\b");
        if(count.Success){
            var token=count.Groups["n"].Value;
            var n=token switch {
                "um" or "uma"=>1,"dois" or "duas"=>2,"tres"=>3,"quatro"=>4,"cinco"=>5,
                "seis"=>6,"sete"=>7,"oito"=>8,"nove"=>9,"dez"=>10,
                _=>int.TryParse(token,NumberStyles.None,CultureInfo.InvariantCulture,out var parsed)?parsed:-1
            };
            return n is >=1 and <=120?n:-1;
        }
        return Regex.IsMatch(s,@"\b(?:parcelei|parcelar|parcelad[oa]|parcelamento|em parcelas|em prestacoes|prestacoes|dividi|dividid[oa] em)\b")?0:1;
    }
}
