using Application.Commands;
using Application.Common;
using Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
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

            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 100 ||
                string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 50 || request.DisplayOrder < 0)
                return ServiceResult<IdDto>.Failed("عنوان، کد یا ترتیب نمایش روش پرداخت معتبر نیست.");
            if (request.Code == "Kartik" && (!request.IsOnline ||
                !string.IsNullOrWhiteSpace(request.ConfigJson)))
                return ServiceResult<IdDto>.Failed("تنظیمات محرمانه کارتیک فقط روی سرور قابل تنظیم است.");
            if (await _repo.Query(x => x.Code == request.Code).AnyAsync(cancellationToken))
                return ServiceResult<IdDto>.Failed("این روش پرداخت قبلاً ثبت شده است.");
            var entity = PaymentMethod.Create(
                request.Title,
                request.Code,
                request.IsOnline,
                request.ConfigJson,
                request.DisplayOrder,
                userId
            );

            // New Kartik rows are deliberately disabled. Existing legacy creation stays compatible.
            if (entity.Code == "Kartik")
            {
                entity.Deactivate(userId);
                entity.SetActive(false, userId);
            }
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

            if (request.Title != null && (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 100) ||
                request.DisplayOrder < 0)
                return ServiceResult<IdDto>.Failed("عنوان یا ترتیب نمایش روش پرداخت معتبر نیست.");
            if (request.Code != null && request.Code != entity.Code)
                return ServiceResult<IdDto>.Failed("کد ارائه‌دهنده قابل تغییر نیست.");
            if (entity.Code == "Kartik" && (request.IsOnline == false ||
                !string.IsNullOrWhiteSpace(request.ConfigJson)))
                return ServiceResult<IdDto>.Failed("تنظیمات محرمانه کارتیک فقط روی سرور قابل تنظیم است.");

            entity.Update(
                request.Title ?? entity.Title,
                request.IsOnline ?? entity.IsOnline,
                entity.Code == "Kartik" ? null : request.ConfigJson ?? entity.ConfigJson,
                request.DisplayOrder ?? entity.DisplayOrder,
                userId
            );

            if (request.IsActive.HasValue)
            {
                if (request.IsActive.Value) entity.Activate(userId);
                else entity.Deactivate(userId);
                entity.SetActive(request.IsActive.Value, userId);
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

        // A disabled provider remains available for historical reconciliation.
        if (entity.Code == "Kartik" || entity.Code == PaymentProviderResolver.LegacyProviderCode)
            return ServiceResult<IdDto>.Failed("روش پرداخت ثبت‌شده را غیرفعال کنید؛ حذف مجاز نیست.");
        entity.Delete(userId);
        await _repo.SaveChangesAsync(cancellationToken);

        return ServiceResult<IdDto>.Ok(new IdDto { Id = entity.Id });
    }
}
