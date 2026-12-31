using Thirdweb;

namespace DCL.Web3.Authenticators
{
    /// <summary>Holds the wallet of the logged in account.</summary>
    public interface IActiveWalletOwner
    {
        /// <summary>Null while no account is logged in.</summary>
        IThirdwebWallet? ActiveWallet { get; }
    }
}
