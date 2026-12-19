import { getTranslations } from 'next-intl/server';

import { serverApiBaseUrl } from '@lib/api';
import { loadFailure, safeFetchJson } from '@lib/safeFetch';
import { SimpleResponse } from '@models/base';
import { ISpecificationResponse } from '@models/product';
import ApiErrorNotice from '@components/molecules/apiErrorNotice';

export default async function ProductSpecs({ id }: { id: number }) {
  const t = await getTranslations();
  const result = await safeFetchJson<SimpleResponse<ISpecificationResponse>>(
    `${serverApiBaseUrl}/Products/getSpecifications/${id}`,
    { next: { revalidate: 36, tags: ['products'] } },
  );
  const failure = loadFailure(result);
  if (failure) return <ApiErrorNotice message={failure} />;
  const specs =
    result.ok && result.data?.isSuccess !== false ? result.data?.data : null;

  if (!specs || !specs.specifications?.length) {
    return <p className="text-sm luca-muted">{t('product.noSpecs')}</p>;
  }

  return (
    <table className="w-full border-collapse text-start">
      <caption className="sr-only">{t('product.specs')}</caption>
      <tbody>
        {specs.specifications.map((s, i) => (
          <tr key={i} className="border-t border-[#c9c9c4]">
            <th scope="row" className="py-4 pe-6 font-normal text-[13px] luca-muted">
              {s.key}
            </th>
            <td className="py-4 text-[17px]">{s.value}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
