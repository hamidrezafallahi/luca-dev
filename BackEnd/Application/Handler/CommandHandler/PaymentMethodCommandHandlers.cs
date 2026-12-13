using Application.Commands;
using Application.Common;
using Common;
using MediatR;
using Microsoft.AspNetCore.Http;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

    public class PaymentMethodCommandHandler(IPaymentMethodRepository _repo, IHttpContextAccessor _accessor, IUserRepository _users) : 
        IRequestHandler<CreatePaymentMethodCommand, ServiceResult<IdDto>>,
        IRequestHandler<UpdatePaymentMethodCommand, ServiceResult<IdDto>>,
        IRequestHandler<ActivePaymentMethodCommand, ServiceResult<IdDto>>,
        IRequestHandler<DeletePaymentMethodCommand, ServiceResult<IdDto>>
    {
       
        public async Task<ServiceResult<IdDto>> Handle(CreatePaymentMethodCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            if (!CustomerAccess.IsAccountAdmin(actor)) return CustomerAccess.CommerceDenied<IdDto>();
            var userId = actor.Id;

            var entity = PaymentMethod.Create(
                request.Title,
                request.Code,
                request.IsOnline,
                request.ConfigJson,
                request.DisplayOrder,
                userId
            );

            await _repo.AddAsync(entity);
            await _repo.SaveChangesAsync(cancellationToken);

            return ServiceResult<IdDto>.Ok(new IdDto { Id = entity.Id });
        }
        public async Task<ServiceResult<IdDto>> Handle(UpdatePaymentMethodCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            if (!CustomerAccess.IsAccountAdmin(actor)) return CustomerAccess.CommerceDenied<IdDto>();
            var userId = actor.Id;

            var entity = await _repo.GetByIdAsync(request.Id);
            if (entity == null) return ServiceResult<IdDto>.Failed("روش پرداخت موردنظر پیدا نشد.");

            entity.Update(
                request.Title ?? entity.Title,
                request.IsOnline ?? entity.IsOnline,
                request.ConfigJson ?? entity.ConfigJson,
                request.DisplayOrder ?? entity.DisplayOrder,
                userId
            );

            if (request.IsActive.HasValue)
            {
                if (request.IsActive.Value) entity.Activate(userId);
                else entity.Deactivate(userId);
            }

            await _repo.SaveChangesAsync(cancellationToken);

            return ServiceResult<IdDto>.Ok(new IdDto { Id = entity.Id });
        }
        public async Task<ServiceResult<IdDto>> Handle(ActivePaymentMethodCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            if (!CustomerAccess.IsAccountAdmin(actor)) return CustomerAccess.CommerceDenied<IdDto>();
            var userId = actor.Id;
            var entity = await _repo.GetByIdAsync(request.Id);
            if (entity == null) return ServiceResult<IdDto>.Failed("روش پرداخت موردنظر پیدا نشد.");
        if (request.IsActive) entity.Activate(userId);
            else entity.Deactivate(userId);
            entity.SetActive(request.IsActive, userId);
        await _repo.SaveChangesAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = entity.Id });
        }
    public async Task<ServiceResult<IdDto>> Handle(DeletePaymentMethodCommand request, CancellationToken cancellationToken)
    {
        var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _users);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            if (!CustomerAccess.IsAccountAdmin(actor)) return CustomerAccess.CommerceDenied<IdDto>();
            var userId = actor.Id;

        var entity = await _repo.GetByIdAsync(request.Id);
        if (entity == null) return ServiceResult<IdDto>.Failed("روش پرداخت موردنظر پیدا نشد.");

        entity.Delete(userId);
        await _repo.SaveChangesAsync(cancellationToken);

        return ServiceResult<IdDto>.Ok(new IdDto { Id = entity.Id });
    }
}
