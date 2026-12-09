"use client";

import { useTranslations } from 'next-intl';

import {
  ColumnDef,
  DataTable,
} from '@components/atoms/defaultElements/table';
import CustomPagination from '@components/molecules/pagination';
import ExcelToolbar from '@components/organisms/excelToolbar';
import { normalizeHeroDisplayType } from '@lib/heroContract';
import type { DataResponse } from '@models/base';

import { type AdminRecord, useMobileLandingPages } from './useMobileLandingPages';

type AdminListProps = {
  list?: DataResponse<AdminRecord>;
  entity: string;
  filter?: string;
};

function AdminList({ list, entity, filter }: AdminListProps) {
  const t = useTranslations();
  const isLanding = entity.toLowerCase() === 'landing';
  const mobile = useMobileLandingPages(isLanding ? list : undefined, filter);

  if (!list?.columnsJson || !list?.actionsJson) {
    return (
      <div className="admin-page">
        <div className="admin-panel admin-empty">
          <p className="admin-empty-title">{t('admin.listLoadError')}</p>
        </div>
      </div>
    );
  }

  let columns: ColumnDef<Record<string, unknown>>[] = [];
  let actions: string[] = [];

  try {
    columns = JSON.parse(list.columnsJson);
    actions = JSON.parse(list.actionsJson);
  } catch {
    return (
      <div className="admin-page">
        <div className="admin-panel admin-empty">
          <p className="admin-empty-title">{t('admin.listLoadError')}</p>
        </div>
      </div>
    );
  }

  const { totalCount, pageNumber, pageSize } = list;
  const records = mobile.records ?? list.records;
  const optionalColumns: ColumnDef<AdminRecord>[] = [
    ...columns.map((column) => {
      const label = `admin.heroStudio.listColumns.${column.Accessor}`;
      return isLanding && t.has(label) ? { ...column, Header: t(label) } : column;
    }),
    {
      Header: t('general.actions'),
      Accessor: 'options',
      Type: 'action',
    },
  ];

  const optionalRecords = records.map((r) => ({
    ...r,
    ...(isLanding ? { heroDisplayType: t(`admin.heroStudio.preset.${normalizeHeroDisplayType(r.heroDisplayType)}`) } : {}),
    options: actions,
  }));

  return (
    <div className="admin-page">
      <header className="admin-page-header">
        <div>
          <h1 className="admin-page-title">
            {isLanding ? t('admin.heroStudio.listTitle') : t('admin.listTitle', { entity })}
          </h1>
          <p className="admin-page-subtitle">{t(isLanding ? 'admin.heroStudio.listSubtitle' : 'admin.listSubtitle')}</p>
        </div>
        <span className="admin-badge admin-badge-success">
          {t('admin.totalRecords', { count: totalCount })}
        </span>
      </header>

      <div className={`admin-panel min-w-0 overflow-hidden${isLanding ? ' [&_.admin-table_th]:whitespace-normal [&_.admin-record-card-row]:[overflow-wrap:anywhere]' : ''}`}>
        <DataTable
          actions={actions}
          columns={optionalColumns}
          data={optionalRecords}
          entity={entity}
          pageSize={pageSize || 10}
          wideLayout={isLanding}
          toolbarActions={({ selectedIds, search }) => (
            <ExcelToolbar entity={entity} selectedIds={selectedIds} search={search} />
          )}
        />
        {mobile.hasMore && (
          <div ref={mobile.sentinel} className="flex flex-col items-center gap-2 p-4 lg:hidden">
            {mobile.error && <p role="alert">{t('admin.listLoadError')}</p>}
            <button
              type="button"
              className="admin-btn min-h-11"
              disabled={mobile.loading}
              onClick={mobile.loadNext}
            >
              {t(mobile.loading ? 'general.loading' : mobile.error ? 'store.retry' : 'general.loadMore')}
            </button>
          </div>
        )}
        <div className={isLanding ? 'hidden p-4 lg:block' : 'admin-pagination-bar'}>
          <CustomPagination
            total={totalCount}
            showSizeChanger={true}
            showTitle={true}
            current={pageNumber || 1}
            pageSize={pageSize || 10}
          />
        </div>
      </div>
    </div>
  );
}

export default AdminList;
