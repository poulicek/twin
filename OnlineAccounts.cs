namespace Twin;

// An account the user is signed in to: what the menus call it, the root of its drive, how to sign out of it.
internal sealed record OnlineAccount(string Service, string Name, string Root, Action SignOut)
{
    public string Label => Name.Length > 0 ? $"{Service} – {Name}" : Service;      // the name of the first account is known only after its drive was opened once
}
