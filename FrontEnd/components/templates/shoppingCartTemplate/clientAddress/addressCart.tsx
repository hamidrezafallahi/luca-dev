import React, {
  Dispatch,
  SetStateAction,
} from 'react';

import { useTranslations } from 'next-intl';
import {
  shallowEqual,
  useDispatch,
} from 'react-redux';

import { Button } from '@components/atoms/defaultElements/customButton';
import { Checkbox } from '@components/atoms/defaultElements/customCheckbox';
import {
  EditIcon,
  SpinnerIcon,
  Trash2Icon,
} from '@components/atoms/iconComponents';
import { useGetConditionallyMutation } from '@services/base';
import { setAddress } from '@slice/shoppingCartSlice';
import { useAppSelector } from '@store/index';

import { IAddress } from '../type';

interface IProps {
  address: IAddress;
  refetch: () => void;
  setShowAddForm: Dispatch<SetStateAction<boolean>>;
  setNewAddress: Dispatch<SetStateAction<IAddress>>;
}
function AddressCart({...props}: IProps) {
  const {address, refetch, setNewAddress, setShowAddForm} = props;
  const t = useTranslations();
  const [defaultMutate, {isLoading: defaultLoading}] =
    useGetConditionallyMutation();
  const [deleteMutate, {isLoading: deleteLoading}] =
    useGetConditionallyMutation();
  const dispatch = useDispatch();
  const selectedAddress = useAppSelector(
    (state) => state.withPersist.ShoppingCart.address,
    shallowEqual,
  );
  const handleEditAddress = (addr: IAddress) => {
    setShowAddForm(true);
    setNewAddress({...addr, isEdit: true});
  };
  const handleSetDefault = async (addressId: number) => {
    try {
      const res = await defaultMutate({
        url: `/Address/set-default`,
        method: "PUT",
        body: {
          id: addressId,
        },
      }).unwrap();

      if (res.isSuccess) {
        refetch();
      }
    } catch {
      // baseQueryByToken already showed the reason.
    }
  };
  const handleDeleteAddress = async (addressId: number) => {
    try {
      const res = await deleteMutate({
        url: `/address/${addressId}`,
        method: "DELETE",
      }).unwrap();

      if (res.isSuccess) {
        refetch();
      }
    } catch {
      // baseQueryByToken already showed the reason.
    }
  };

  return (
    <div
      className={`flex w-full min-w-0 flex-col gap-3 border bg-store-surface p-4 text-start sm:p-5 ${
        selectedAddress?.id === address.id
          ? "border-store-text"
          : "border-store-border"
      }`}
    >
      <button
        type="button"
        aria-pressed={selectedAddress?.id === address.id}
        onClick={() => dispatch(setAddress({address}))}
        className="flex flex-wrap items-start justify-between gap-2 text-start focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
      >
        <span className="min-w-0 flex-1 basis-40 space-y-1 text-sm [overflow-wrap:anywhere]">
          <span className="block">
            {address.name} {address.phoneNumber}
          </span>

          <span className="block text-xs text-store-subtle">
            {address.postalCode} {address.fullAddress}
          </span>

          <span className="block text-xs text-store-subtle">{address.state}</span>
        </span>

        {address.isDefault && (
          <span className="luca-badge luca-badge-solid">{t("general.default")}</span>
        )}
      </button>

      <div className="flex flex-col gap-2 border-t border-store-border pt-2 sm:flex-row sm:flex-wrap sm:items-center sm:justify-between">
        <label className="flex min-h-10 items-center gap-2 text-xs text-store-subtle">
          <span>
            {t("address.chooseAsDefault")}
          </span>
          <Checkbox
            checked={address.isDefault}
            disabled={defaultLoading}
            onChange={() => handleSetDefault(address.id!)}
            className="shrink-0 border-store-border"
          />
          {defaultLoading && <span aria-hidden="true"><SpinnerIcon /></span>}
        </label>
        <div className="grid grid-cols-2 gap-2">
          <Button
            type="button"
            size="sm"
            variant="ghost"
            onClick={() => handleEditAddress(address)}
            className="min-w-0 !h-auto min-h-10 !whitespace-normal !px-2 focus-visible:!outline focus-visible:!outline-2 focus-visible:!outline-primary"
          >
            <EditIcon />
            <span className="text-xs [overflow-wrap:anywhere]">{t("general.edit")}</span>
          </Button>
          <Button
            type="button"
            size="sm"
            variant="ghost"
            disabled={deleteLoading}
            onClick={() => handleDeleteAddress(address.id!)}
            className="min-w-0 !h-auto min-h-10 !whitespace-normal !px-2 focus-visible:!outline focus-visible:!outline-2 focus-visible:!outline-primary"
          >
            {deleteLoading ? <SpinnerIcon /> : <Trash2Icon config={{className: "stroke-error"}} />}
            <span className="text-xs [overflow-wrap:anywhere]">{t("general.delete")}</span>
          </Button>
        </div>
      </div>
    </div>
  );
}

export default AddressCart;
