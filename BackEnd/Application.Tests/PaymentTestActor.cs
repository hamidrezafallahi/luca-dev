using Microsoft.AspNetCore.Http;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using System.Reflection;
using System.Security.Claims;

namespace Application.Tests;

public static class PaymentTestActor
{
    internal static HttpContextAccessor Context(int id, string role = "Admin") => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role)], "test"))
        }
    };
    internal static IUserRepository Repository(int id, int roleId, bool active = true)
    {
        var user = User.Create("fixture", "fixture@example.test", "09000000008", "");
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(user, id);
        user.SetRole(new Role { Id = roleId, RoleName = "fixture" }, id);
        user.SetActive(active, id);
        var proxy = DispatchProxy.Create<IUserRepository, ActorProxy>();
        ((ActorProxy)(object)proxy).Actor = user;
        return proxy;
    }
    public class ActorProxy : DispatchProxy
    {
        public User Actor { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IUserRepository.GetByIdAsync)
                ? Task.FromResult<User?>(args != null && (int)args[0]! == Actor.Id ? Actor : null)
                : throw new NotSupportedException(method?.Name);
    }
}
