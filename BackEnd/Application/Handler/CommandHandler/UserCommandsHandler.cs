using Application.Common;
using Application.Common.Interfaces;
using Common;
using MediatR;
using Microsoft.AspNetCore.Http;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using Services.Services.Uploader.DTO;


namespace Application.Handler.CommandHandler
{
    public class UserCommandsHandler(IUserRepository _userRepo,
            IProductOfferRepository _productOfferRepo,
            IUploaderService _uploaderService,
            IUserAddressRepository _addressRepo,
            IHttpContextAccessor _accessor) :
        IRequestHandler<UpdateUserProfileCommand, ServiceResult<IdDto>>,
        IRequestHandler<AddUserAddressCommand, ServiceResult<IdDto>>,
        IRequestHandler<ActiveUserAddressCommand, ServiceResult<IdDto>>,
        IRequestHandler<DeleteUserAddressCommand, ServiceResult<IdDto>>,
        IRequestHandler<SetDefaultUserAddressCommand, ServiceResult<IdDto>>,
        IRequestHandler<UpdateUserAddressCommand, ServiceResult<IdDto>>
    {

        public async Task<ServiceResult<IdDto>> Handle(UpdateUserProfileCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _userRepo);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var user = request.UserId == 0 || request.UserId == actor.Id
                ? actor : await _userRepo.GetByIdAsync(request.UserId);
            if (user == null || (user.Id != actor.Id && !CustomerAccess.CanManageUser(actor, user)))
                return ServiceResult<IdDto>.Failed("دسترسی به این پروفایل مجاز نیست.", ErrorCodes.Forbidden);
            user.UpdateProfile(request.FullName, request.PhoneNumber, request.UserDescription, actor.Id);
            if (request.UserImageFile != null)
            {
                var oldImage = user.Image;
                var uploadDto = new UploadDTO
                {
                    File = request.UserImageFile,
                    Path = UploadPaths.Users(user.Id)
                };
                var imageUrl = await _uploaderService.UploadAsWebp(uploadDto);
                if (!UploadPaths.IsStoredPath(imageUrl))
                    return ServiceResult<IdDto>.Failed("آپلود تصویر پروفایل ناموفق بود");

                user.SetImage(imageUrl!, actor.Id);
                await _userRepo.SaveChangesAsync(cancellationToken);

                // Only now: a failed upload or save must leave the current picture in place.
                await _uploaderService.DeleteStoredFile(oldImage, UploadPaths.Users(user.Id));
            }
            await _userRepo.SaveChangesAsync(cancellationToken);

            return ServiceResult<IdDto>.Ok(new IdDto { Id = user.Id });
        }
        public async Task<ServiceResult<IdDto>> Handle(AddUserAddressCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _userRepo);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var ownerId = request.UserId ?? actor.Id;
            if (!CustomerAccess.CanAccessAddress(actor, ownerId)) return AddressDenied();
            var owner = ownerId == actor.Id ? actor : await _userRepo.GetByIdAsync(ownerId);
            if (owner == null || !owner.IsActive || owner.IsDeleted) return AddressDenied();
            var address = UserAddress.Create(owner.Id, request.Name, request.PhoneNumber,
                request.City, request.State, request.PostalCode, request.FullAddress, actor.Id);
            owner.AddAddress(address, actor.Id);
            await _userRepo.SaveChangesAsync(cancellationToken);
            return ServiceResult<IdDto>.Ok(new IdDto { Id = address.Id });
        }

        public async Task<ServiceResult<IdDto>> Handle(ActiveUserAddressCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _userRepo);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var address = await _addressRepo.GetByIdAsync(request.Id);
            if (address == null || address.IsDeleted || !CustomerAccess.CanAccessAddress(actor, address.UserId)) return AddressDenied();
            if (!request.IsActive && address.IsDefault) address.SetDefault(false, actor.Id);
            address.SetActive(request.IsActive, actor.Id);
            await _addressRepo.SaveChangesAsync(cancellationToken);
            return ServiceResult<IdDto>.Ok(new IdDto { Id = address.Id });
        }

        public async Task<ServiceResult<IdDto>> Handle(DeleteUserAddressCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _userRepo);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var address = await _addressRepo.GetByIdAsync(request.Id);
            if (address == null || address.IsDeleted || !CustomerAccess.CanAccessAddress(actor, address.UserId)) return AddressDenied();
            if (address.IsDefault) address.SetDefault(false, actor.Id);
            address.Delete(actor.Id);
            await _addressRepo.SaveChangesAsync(cancellationToken);
            return ServiceResult<IdDto>.Ok(new IdDto { Id = address.Id });
        }

        public async Task<ServiceResult<IdDto>> Handle(UpdateUserAddressCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _userRepo);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            var address = await _addressRepo.GetByIdAsync(request.Id);
            if (address == null || address.IsDeleted || !CustomerAccess.CanAccessAddress(actor, address.UserId) ||
                (request.UserId.HasValue && request.UserId.Value != address.UserId)) return AddressDenied();
            address.Update(actor.Id, request.Name, request.PhoneNumber, request.City,
                request.State, request.PostalCode, request.FullAddress);
            await _addressRepo.SaveChangesAsync(cancellationToken);
            return ServiceResult<IdDto>.Ok(new IdDto { Id = address.Id });
        }

        public async Task<ServiceResult<IdDto>> Handle(SetDefaultUserAddressCommand request, CancellationToken cancellationToken)
        {
            var actor = await CustomerAccess.ActiveActorAsync(_accessor.HttpContext, _userRepo);
            if (actor == null) return ServiceResult<IdDto>.Unauthorized();
            // Always operate on the caller's own address book, even for an admin.
            var addresses = (await _addressRepo.GetAddressesByUserIdAsync(actor.Id))
                .Where(a => !a.IsDeleted && a.UserId == actor.Id).ToList();
            if (!addresses.Any(a => a.Id == request.Id && a.IsActive)) return AddressDenied();
            foreach (var address in addresses)
                address.SetDefault(address.Id == request.Id, actor.Id);
            await _addressRepo.SaveChangesAsync(cancellationToken);
            return ServiceResult<IdDto>.Ok(new IdDto { Id = request.Id });
        }

        private static ServiceResult<IdDto> AddressDenied() =>
            ServiceResult<IdDto>.Failed("آدرس موردنظر در دسترس نیست.", ErrorCodes.Forbidden);
    }
}
