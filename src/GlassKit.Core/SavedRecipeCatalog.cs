using System.Security.Cryptography;

namespace GlassKit.Core;

// This value is not a path, command, URL, process ID or generic Launcher Hit.
// The Name is a visible exact label. Raw document revision and canonical recipe
// fingerprint allow the host to reject stale search hits before preview.
public sealed record SavedRecipeReference(string Name,string Revision,string Fingerprint);
public static class SavedRecipeCatalog{
    static string Fingerprint(ActionRecipe recipe)=>Convert.ToHexString(SHA256.HashData(RecipeJson.Write([recipe])));
    public static IReadOnlyList<SavedRecipeReference> List(RecipeStoreSnapshot snapshot){
        ArgumentNullException.ThrowIfNull(snapshot);
        return Array.AsReadOnly(snapshot.Recipes.Select(x=>new SavedRecipeReference(x.Name,snapshot.Revision,Fingerprint(x))).ToArray());
    }
    public static ActionRecipe? Resolve(RecipeStoreSnapshot snapshot,SavedRecipeReference reference){
        ArgumentNullException.ThrowIfNull(snapshot);ArgumentNullException.ThrowIfNull(reference);
        if(!string.Equals(snapshot.Revision,reference.Revision,StringComparison.Ordinal))return null;
        var recipe=snapshot.Recipes.SingleOrDefault(x=>string.Equals(x.Name,reference.Name,StringComparison.Ordinal));
        return recipe!=null&&string.Equals(Fingerprint(recipe),reference.Fingerprint,StringComparison.Ordinal)?recipe:null;
    }
}
